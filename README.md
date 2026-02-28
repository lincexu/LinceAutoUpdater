# LinceAutoUpdater

BepInEx 5 Patcher 插件 —— 在游戏启动时自动检测 Steam Workshop 中的新版 [LinceMultipleLovers](https://github.com/lincexu/LinceMultipleLovers) 并完成替换，无需手动操作或重启。

## 工作原理

BepInEx 5 的加载顺序为：

```
Doorstop → Preloader (patchers/) → Chainloader (plugins/)
```

本 Patcher 部署在 `BepInEx/patchers/`，在 **Chainloader 加载插件之前** 执行 `Initialize()`。此时插件 DLL 尚未被锁定，可以安全地直接覆盖替换。

### 流程

1. **读取版本** — 比对 `BepInEx/plugins/LinceMultipleLovers/LinceMultipleLovers.dll` 与 Steam Workshop 目录中同名 DLL 的 `AssemblyVersion`
2. **版本更高** — 备份旧版为 `.bak`，将 Workshop DLL 复制覆盖到 plugins 目录
3. **Chainloader** — 正常加载已更新的插件，整个过程对用户透明

### 路径推算

```
游戏目录:  {SteamLibrary}/steamapps/common/StudentAge/
Workshop:  {SteamLibrary}/steamapps/workshop/content/1991040/3664637444/LinceMultipleLovers/
```

Patcher 从游戏可执行文件路径向上查找 `steamapps` 目录，自动推算 Workshop 路径。

## 安装

将编译产物 `LinceAutoUpdater.dll` 放入：

```
{游戏根目录}/BepInEx/patchers/
```

## 编译

```bash
dotnet build -c Release
```

PostBuild 事件会自动将 DLL 复制到 `BepInEx/patchers/`。

> **依赖**: BepInEx 5.4.x（引用 `BepInEx.dll`、`Mono.Cecil.dll`）

## 日志

更新结果记录在 `BepInEx/LogOutput.log` 中，搜索 `LinceAutoUpdater` 或 `[自动更新]`：

```
[Info:LinceAutoUpdater] [自动更新] 当前版本: 0.1.3.0, Workshop 版本: 0.1.3.1
[Info:LinceAutoUpdater] [自动更新] 已备份旧版本 → ...dll.bak
[Info:LinceAutoUpdater] [自动更新] ✓ 已将插件从 v0.1.3.0 更新到 v0.1.3.1
```

## 许可

MIT
