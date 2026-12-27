# KKModKit 1.2.0 · Koikatu Mod 开发框架

适合通过编程助手开发 Mod，也支持直接编写 C#。从空目录创建 BepInEx 项目，编译后在独立游戏副本中检查加载，再生成可安装的 ZIP。框架本身无需放入游戏目录。

## 功能与边界

| 操作 | 框架提供的功能 |
| --- | --- |
| 创建项目 | 生成 C#、Harmony 和 BepInEx 工程骨架，可选 KKAPI 引用 |
| 编译 | 使用 .NET 8 SDK 构建 net35 项目，支持单项目、并行构建和隔离检查 |
| 沙盒 | 按项目和依赖模式隔离游戏副本、配置和用户数据，检查启动日志 |
| 打包 | 将当前项目的主 DLL 放到游戏可识别的插件目录结构内 |
| 资源包 | 创建清单、生成 AssetBundle、打包 zipmod 并验证 Sideloader 加载 |
| 辅助工具 | VS Code 任务和可选的本地程序集反编译命令 |

随包提供框架脚本、工程模板和沙盒调试插件源码。游戏、玩法插件、测试卡、工具二进制、编译产物和个人配置均不包含在内。

## 运行环境

- **系统**　Windows 10/11 x64，Windows PowerShell 5.1。沙盒使用目录联接，建议使用本地 NTFS 磁盘。
- **游戏**　自行准备 Koikatu、BepInEx 5.4.x 和 0Harmony。游戏根目录中应有 `Koikatu.exe`、`winhttp.dll` 和 `doorstop_config.ini`。
- **开发工具**　安装 .NET 8 SDK。运行 `dotnet --list-sdks` 应列出 8.0.x。仅安装运行时无法构建。也可自行把便携 SDK 放到框架的 `.tools/dotnet/`。
- **网络**　首次构建需要访问 NuGet、BepInEx 和 IllusionMods 包源。可选 KKAPI 模板需要自行在游戏中安装对应依赖，详见 README.md。

## 用自然语言开始

解压到独立工作目录后，用能访问本地文件和终端的编程助手打开该目录。向助手提供游戏根目录，说明想实现的效果。例如可以发送下面的请求。

> 请先阅读 AGENTS.md 和 README.md。帮我创建一个 Mod，在游戏启动时显示一条可配置的欢迎消息。请在独立沙盒验证，给我安装包、使用和卸载说明，不要改动正式游戏。

不自动读取 AGENTS.md 的助手需要手动指定该文件。只有聊天能力的工具不能代替本机执行和实机验证。下方命令也可由开发者手动执行。

## 首次使用

1. 解压 GitHub Release 中的 KKModKit 发布 ZIP，无需密码。将框架放在游戏目录之外的独立可写目录。请勿把框架解压到 BepInEx 下。
2. 打开包含 `setup.cmd` 的目录，在此处启动 PowerShell。依次运行下方命令。第一行会提示输入游戏根目录，请粘贴完整路径，不加引号。
3. 沙盒启动后检查游戏能否进入标题界面。日志应显示 `Loading [MyMod 1.0.0]` 和加载完成标记。退出沙盒后执行最后一条打包命令。

```powershell
$env:KK_GAME_DIR = Read-Host '请输入游戏根目录'
.\setup.cmd
.\new-plugin.cmd MyMod -Guid org.example.mymod
.\build.cmd -Project MyMod
.\test.cmd MyMod -SkipBuild
# 退出沙盒后执行
.\package.cmd MyMod
```

`org.example.mymod` 是示例标识，分发自己的插件前请改为全局唯一的 GUID。环境变量仅对当前终端及子进程有效。新终端需要重新设置，也可以在 Windows 用户环境变量中配置。

## 可选沙盒插件

调试工具仅以源码提供，首次启用时自动编译。普通测试仍使用 `test.cmd`。用户插件的安装包不包含这些工具。

| 工具 | 使用场景 |
| --- | --- |
| DevTestPlugin | 检查 BepInEx、配置、协程和 Harmony 回调 |
| TestHarness | 查询状态、切换场景、加载与卸载临时补丁 |
| HCameraPresets | 保存和恢复机位，导出 PNG、MP4 和逐帧 CSV |

### 不退出游戏调试

已有 MyMod 项目时，在设置过游戏路径的终端依次运行。启动后先等待标题，查看状态，再进入 Maker。以下示例创建一次 Probe，后续修改热补丁时只需重新执行 reload。

```powershell
.\live.cmd MyMod start
.\live.cmd MyMod wait_title
.\live.cmd MyMod enter_maker
.\live.cmd MyMod new Probe
.\live.cmd MyMod reload Probe
.\live.cmd MyMod state
.\live.cmd MyMod unload Probe
.\live.cmd MyMod exit_maker
.\live.cmd MyMod quit
```

### 固定机位与影像导出

在游戏中自行准备 LitJSON.dll，再用 `live.cmd MyMod start -Camera` 启动工具沙盒。准备自己的测试卡后进入 H 场景，按左 Ctrl + 左 Shift + K 打开相机面板。默认不显示。

截图不需要编码器。录像需另备 FFmpeg，按左 Ctrl + 左 Shift + R 开始或停止。卡片、编码器和输出路径见 README.md。不要将调试工具或采集文件放入玩家安装包。

## 制作 Sideloader 资源包

只做资源包时，无需创建 C# 插件。准备 7-Zip，或把 `7z.exe`、`7z.dll` 放进框架的 `.tools/`。下方示例用一段自写文本生成可验证的 AssetBundle。请替换示例 GUID 和公开署名。

```powershell
.\zipmod.cmd Demo new -Guid org.example.demo -Author DemoTeam
$env:KK_UNITY_EXE = Read-Host '输入 Unity 5.6.2f1 的 Unity.exe 路径'
Set-Content zipmods\Demo\Assets\hello.txt hello -Encoding UTF8
.\zipmod.cmd Demo bundle
.\zipmod.cmd Demo check
.\zipmod.cmd Demo build
```

已有游戏兼容资源时，可跳过设置 Unity、创建文本和执行 bundle 三步。将资源按游戏路径放进 `zipmods/Demo/abdata/`，编辑同级 `manifest.xml`。支持 .unity3d、.png 和 .csv。发布前检查署名、版本和资源授权。

### 沙盒验证与安装

完成首次环境设置并准备 README 所列 Framework 依赖。启动命令会重新打包并部署到独立沙盒。用以下命令确认加载、进入标题、退出和卸载。

```powershell
.\zipmod.cmd Demo start
.\live.cmd Demo wait_title -Zipmod
.\live.cmd Demo quit -Zipmod
.\zipmod.cmd Demo remove
```

看到 `Sideloader OK` 后核对 GUID 和版本。示例文本没有菜单入口。服装、饰品等还需相应列表和资源引用，须在目标场景检查实际效果。

交付 `dist/Demo.zipmod`。使用者关闭游戏后，将原文件放到装有 Sideloader 的游戏根目录下的 `mods/`，无需解压。升级时移出同 GUID 旧包。回退时移出新版，放回原文件。

## 验证结果

- **编译**　生成 `dist/MyMod/MyMod.dll`。修改代码后运行 `test.cmd MyMod` 会先重新构建。
- **启动**　查看 `.sandbox/MyMod-Clean/BepInEx/LogOutput.log`。启动检查只确认 BepInEx 加载过程，具体玩法由开发者自行验证。
- **交付**　查看 `dist/MyMod.zip`，默认仅有 `BepInEx/plugins/MyMod/MyMod.dll`。依赖、资源和原生库需按项目需要单独整理。

## 升级、回退与数据保护

1. 新版本解压到另一个空目录。保留旧框架，迁移自己的 `src/`、`zipmods/`、必要资源和自定义构建设置。不要直接覆盖新版本的公共脚本。
2. 重新设置游戏路径，运行环境检查和构建。新建沙盒验证后再迁移需要的测试数据。出现问题时切回旧目录，原工作区保持可用。
3. 沙盒通过 `abdata` 联接读取原游戏资源。联接不提供写保护，不要在该目录修改或删除资源。测试会改写游戏资源的代码时请使用完整的游戏副本。
4. 卸载前关闭沙盒并备份源码和测试数据。先用资源管理器删除沙盒内的 `abdata` 联接本身，确认原始资源仍在，再移除不再使用的工作区。

## 常见问题

- **找不到游戏或 SDK**　确认环境变量指向包含游戏可执行文件的目录，检查 .NET 8 SDK 和 BepInEx 核心文件。运行命令的终端必须能读取该变量。
- **依赖还原失败**　检查网络和 `nuget.config` 中的包源。框架不附带依赖缓存，也不要求将访问凭据写入工程。
- **项目未加载**　确认进程和依赖匹配，检查插件的显示名称、GUID 及日志。使用 KKAPI 模板时执行 `test.cmd MyMod -Mode Framework`。
