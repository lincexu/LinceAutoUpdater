using BepInEx.Logging;
using Mono.Cecil;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace LinceAutoUpdater
{
    /// <summary>
    /// BepInEx Patcher: 在 Chainloader 加载插件之前执行。
    /// 直接比对 Workshop DLL 与 plugins DLL 的版本，若有新版则立即替换。
    /// 此时插件 DLL 尚未被锁定，替换必定成功，无需重启。
    /// </summary>
    public static class LinceAutoUpdaterPatcher
    {
        public static IEnumerable<string> TargetDLLs { get; } = Array.Empty<string>();

        private static readonly ManualLogSource Logger = BepInEx.Logging.Logger.CreateLogSource("LinceAutoUpdater");

        private const string SteamAppId = "1991040";
        private const string BackupSuffix = ".bak";
        private static readonly string[] ManagedBepInExSubDirs = { "plugins", "config", "patchers" };

        private const string StateRelativePath = @"BepInEx\config\LinceAutoUpdater\state.json";

        public static void Patch(AssemblyDefinition assembly) { }

        /// <summary>
        /// Patcher 入口 - 在所有插件加载之前执行
        /// </summary>
        public static void Initialize()
        {
            try
            {
                var gameRoot = GetGameRoot();
                if (string.IsNullOrWhiteSpace(gameRoot))
                {
                    Logger.LogError("[自动更新] 无法确定游戏根目录，跳过");
                    return;
                }

                var gameRootPath = gameRoot!;

                var workshopRoot = GetWorkshopContentRoot(gameRootPath);
                Logger.LogInfo($"[自动更新] Workshop 根目录: {workshopRoot}");

                if (!Directory.Exists(workshopRoot))
                {
                    Logger.LogInfo("[自动更新] 未找到 Workshop 目录，跳过");
                    return;
                }

                var statePath = Path.Combine(gameRootPath, StateRelativePath);
                var state = LoadState(statePath);

                var total = 0;
                var updated = 0;
                var skipped = 0;

                foreach (var itemDir in Directory.GetDirectories(workshopRoot))
                {
                    var itemId = Path.GetFileName(itemDir) ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(itemId))
                    {
                        continue;
                    }

                    total++;

                    try
                    {
                        var structureType = DetectModStructureType(itemDir);
                        if (structureType == null)
                        {
                            skipped++;
                            continue;
                        }

                        var managedFiles = EnumerateManagedFiles(itemDir, structureType.Value).ToList();
                        if (managedFiles.Count == 0)
                        {
                            skipped++;
                            continue;
                        }

                        var currentSignature = BuildManagedSignature(managedFiles);
                        if (state.ItemSignatures.TryGetValue(itemId, out var previousSignature)
                            && string.Equals(previousSignature, currentSignature, StringComparison.Ordinal))
                        {
                            Logger.LogInfo($"[自动更新] [{itemId}] 无变化，跳过");
                            skipped++;
                            continue;
                        }

                        ApplyManagedFiles(gameRootPath, managedFiles, itemId);
                        state.ItemSignatures[itemId] = currentSignature;

                        updated++;
                        Logger.LogInfo($"[自动更新] [{itemId}] 已同步 {managedFiles.Count} 个文件");
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError($"[自动更新] [{itemId}] 更新失败: {ex}");
                    }
                }

                SaveState(statePath, state);
                Logger.LogInfo($"[自动更新] 扫描完成：总条目 {total}，已更新 {updated}，已跳过 {skipped}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[自动更新] 更新失败: {ex}");
            }
        }

        public static void Finish() { }

        private static string? GetGameRoot()
        {
            var mainModulePath = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(mainModulePath))
            {
                return null;
            }

            return Path.GetDirectoryName(mainModulePath);
        }

        private static string GetWorkshopContentRoot(string gameRoot)
        {
            var steamappsDir = FindParentDir(gameRoot, "steamapps");
            if (string.IsNullOrWhiteSpace(steamappsDir))
            {
                steamappsDir = Path.GetFullPath(Path.Combine(gameRoot, "..", ".."));
            }

            return Path.Combine(steamappsDir, "workshop", "content", SteamAppId);
        }

        private static ModStructureType? DetectModStructureType(string modDir)
        {
            if (Directory.Exists(Path.Combine(modDir, "BepInEx")))
            {
                return ModStructureType.Standard;
            }

            if (Directory.EnumerateFiles(modDir, "*.dll", SearchOption.AllDirectories).Any())
            {
                return ModStructureType.Flat;
            }

            return null;
        }

        private static IEnumerable<ManagedFile> EnumerateManagedFiles(string modDir, ModStructureType structureType)
        {
            if (structureType == ModStructureType.Flat)
            {
                foreach (var file in Directory.EnumerateFiles(modDir, "*.dll", SearchOption.AllDirectories))
                {
                    var relPath = GetRelativePathCompat(modDir, file).Replace('\\', '/');
                    yield return new ManagedFile(file, $"plugins/{relPath}");
                }

                yield break;
            }

            var bepInExRoot = Path.Combine(modDir, "BepInEx");
            foreach (var sub in ManagedBepInExSubDirs)
            {
                var source = Path.Combine(bepInExRoot, sub);
                if (!Directory.Exists(source))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    var relInsideSub = GetRelativePathCompat(source, file).Replace('\\', '/');
                    yield return new ManagedFile(file, $"{sub}/{relInsideSub}");
                }
            }
        }

        private static string GetRelativePathCompat(string basePath, string fullPath)
        {
            var baseUri = new Uri(AppendDirectorySeparator(Path.GetFullPath(basePath)));
            var fullUri = new Uri(Path.GetFullPath(fullPath));
            var relativeUri = baseUri.MakeRelativeUri(fullUri);
            return Uri.UnescapeDataString(relativeUri.ToString()).Replace('/', Path.DirectorySeparatorChar);
        }

        private static string AppendDirectorySeparator(string path)
        {
            if (path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                || path.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                return path;
            }

            return path + Path.DirectorySeparatorChar;
        }

        private static string BuildManagedSignature(IReadOnlyList<ManagedFile> managedFiles)
        {
            var builder = new StringBuilder();

            using (var sha = SHA256.Create())
            {
                foreach (var file in managedFiles.OrderBy(x => x.RelativePath, StringComparer.OrdinalIgnoreCase))
                {
                    using (var stream = File.OpenRead(file.SourcePath))
                    {
                        var fileHash = Convert.ToBase64String(sha.ComputeHash(stream));
                        builder
                            .Append(file.RelativePath)
                            .Append('|')
                            .Append(fileHash)
                            .Append(';');
                    }
                }

                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(builder.ToString())));
            }
        }

        private static void ApplyManagedFiles(string gameRoot, IReadOnlyList<ManagedFile> managedFiles, string itemId)
        {
            foreach (var file in managedFiles)
            {
                var destination = Path.Combine(
                    gameRoot,
                    "BepInEx",
                    file.RelativePath.Replace('/', Path.DirectorySeparatorChar));

                var destinationDir = Path.GetDirectoryName(destination);
                if (!string.IsNullOrWhiteSpace(destinationDir))
                {
                    Directory.CreateDirectory(destinationDir);
                }

                TryBackupExistingFile(destination, itemId);
                File.Copy(file.SourcePath, destination, overwrite: true);
            }
        }

        private static void TryBackupExistingFile(string targetFile, string itemId)
        {
            if (!File.Exists(targetFile))
            {
                return;
            }

            var backupPath = targetFile + BackupSuffix;
            try
            {
                File.Copy(targetFile, backupPath, overwrite: true);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[自动更新] [{itemId}] 备份失败（继续更新）: {ex.Message}");
            }
        }

        private static UpdaterState LoadState(string statePath)
        {
            if (!File.Exists(statePath))
            {
                return new UpdaterState();
            }

            try
            {
                using (var stream = File.OpenRead(statePath))
                {
                    var serializer = new DataContractJsonSerializer(typeof(UpdaterState));
                    var state = serializer.ReadObject(stream) as UpdaterState;
                    return state ?? new UpdaterState();
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[自动更新] 读取 state 失败，将重建: {ex.Message}");
                return new UpdaterState();
            }
        }

        private static void SaveState(string statePath, UpdaterState state)
        {
            try
            {
                var dir = Path.GetDirectoryName(statePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                using (var stream = File.Create(statePath))
                {
                    var serializer = new DataContractJsonSerializer(typeof(UpdaterState));
                    serializer.WriteObject(stream, state);
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[自动更新] 写入 state 失败: {ex.Message}");
            }
        }

        private static string? FindParentDir(string startDir, string targetName)
        {
            var dir = startDir;
            for (var i = 0; i < 8 && !string.IsNullOrWhiteSpace(dir); i++)
            {
                if (string.Equals(Path.GetFileName(dir), targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return dir;
                }

                dir = Path.GetDirectoryName(dir);
            }

            return null;
        }

        private sealed class ManagedFile
        {
            public ManagedFile(string sourcePath, string relativePath)
            {
                SourcePath = sourcePath;
                RelativePath = relativePath;
            }

            public string SourcePath { get; }
            public string RelativePath { get; }
        }

        private enum ModStructureType
        {
            Standard,
            Flat,
        }

        [DataContract]
        private sealed class UpdaterState
        {
            [DataMember(Name = "itemSignatures")]
            public Dictionary<string, string> ItemSignatures { get; set; } =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
