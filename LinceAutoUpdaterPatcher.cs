using BepInEx.Logging;
using Mono.Cecil;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;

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
        private const string WorkshopItemId = "3664637444";
        private const string PluginFolderName = "LinceMultipleLovers";
        private const string DllFileName = "LinceMultipleLovers.dll";
        private const string BackupSuffix = ".bak";

        public static void Patch(AssemblyDefinition assembly) { }

        /// <summary>
        /// Patcher 入口 - 在所有插件加载之前执行
        /// </summary>
        public static void Initialize()
        {
            try
            {
                string gameRoot = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                string pluginDllPath = Path.Combine(gameRoot, "BepInEx", "plugins", PluginFolderName, DllFileName);
                string workshopDllPath = GetWorkshopDllPath(gameRoot);

                Logger.LogInfo($"[自动更新] Workshop 路径: {workshopDllPath}");

                if (!File.Exists(workshopDllPath))
                {
                    Logger.LogInfo("[自动更新] 未找到 Workshop DLL，跳过");
                    return;
                }

                if (!File.Exists(pluginDllPath))
                {
                    Logger.LogInfo("[自动更新] 未找到插件 DLL，跳过");
                    return;
                }

                // 比对版本
                Version currentVer = GetVersion(pluginDllPath);
                Version workshopVer = GetVersion(workshopDllPath);

                Logger.LogInfo($"[自动更新] 当前版本: {currentVer}, Workshop 版本: {workshopVer}");

                if (workshopVer <= currentVer)
                {
                    Logger.LogInfo("[自动更新] 当前已是最新版本");
                    return;
                }

                // 验证 Workshop DLL 是有效程序集
                if (!IsValidAssembly(workshopDllPath))
                {
                    Logger.LogError("[自动更新] Workshop DLL 不是有效程序集，跳过");
                    return;
                }

                // 备份当前版本
                string backupPath = pluginDllPath + BackupSuffix;
                try
                {
                    File.Copy(pluginDllPath, backupPath, overwrite: true);
                    Logger.LogInfo($"[自动更新] 已备份旧版本 → {backupPath}");
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"[自动更新] 备份失败（继续更新）: {ex.Message}");
                }

                // 直接替换 - 此时 DLL 未被 Chainloader 锁定
                File.Copy(workshopDllPath, pluginDllPath, overwrite: true);
                Logger.LogInfo($"[自动更新] ✓ 已将插件从 v{currentVer} 更新到 v{workshopVer}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[自动更新] 更新失败: {ex}");
            }
        }

        public static void Finish() { }

        private static string GetWorkshopDllPath(string gameRoot)
        {
            // 游戏: {lib}\steamapps\common\StudentAge
            // Workshop: {lib}\steamapps\workshop\content\{appId}\{itemId}\{folder}\{dll}
            string steamappsDir = FindParentDir(gameRoot, "steamapps");
            if (steamappsDir == null)
                steamappsDir = Path.GetFullPath(Path.Combine(gameRoot, "..", ".."));

            return Path.Combine(steamappsDir, "workshop", "content", SteamAppId, WorkshopItemId, PluginFolderName, DllFileName);
        }

        private static string FindParentDir(string startDir, string targetName)
        {
            string dir = startDir;
            for (int i = 0; i < 5 && dir != null; i++)
            {
                if (Path.GetFileName(dir).Equals(targetName, StringComparison.OrdinalIgnoreCase))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        private static Version GetVersion(string dllPath)
        {
            try { return AssemblyName.GetAssemblyName(dllPath).Version; }
            catch { return new Version(0, 0, 0, 0); }
        }

        private static bool IsValidAssembly(string path)
        {
            try { AssemblyName.GetAssemblyName(path); return true; }
            catch { return false; }
        }
    }
}
