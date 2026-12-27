# KKModKit

[English](README.en.md) · [下载最新版本](https://github.com/lavaluv/KKModKit/releases/latest) · [MIT 许可证](LICENSE)

从 [安装与首次使用](RELEASE.md) 开始。此框架针对 Koikatu 的 Unity 5.6 和 BepInEx 5，构建目标为 .NET Framework 3.5。框架不自动修改游戏目录。

## 与编程助手协作

用助手打开解压后的框架根目录。请它先阅读 [AGENTS.md](AGENTS.md)，再说明功能、触发方式和期望结果。每次新会话都可以从已有工程继续，无需导入对话历史。游戏路径只在本地提供，不写入模板。

## 常用命令

在设置好 `KK_GAME_DIR` 的 PowerShell 终端中运行。示例名可替换为你自己的 C# 标识符，项目文件名、目录名和程序集名应保持一致。

| 命令 | 结果 |
| --- | --- |
| `.\setup.cmd` | 检查游戏引用、SDK，创建工作目录 |
| `.\new-plugin.cmd MyMod -Guid org.example.mymod` | 从模板生成 src/MyMod，拒绝覆盖同名目录 |
| `.\new-plugin.cmd ApiMod -KKAPI` | 增加 KKAPI、ExtensibleSaveFormat 和 Sideloader 引用 |
| `.\build.cmd` | 构建 src 下全部项目，MSBuild 可并行执行 |
| `.\build.cmd -Project MyMod -Configuration Debug -Force` | 重建指定项目；默认不嵌入本机调试路径 |
| `.\build.cmd -Check` | 将检查输出放入 obj/checks，不覆盖 dist |
| `.\sandbox.cmd MyMod` | 把已编译的主 DLL 复制到沙盒，不启动游戏 |
| `.\test.cmd MyMod` | 构建、部署并以 1280 × 720 窗口参数启动，等待加载标记 |
| `.\test.cmd ApiMod -Mode Framework -Fresh` | 把旧沙盒改名留档后新建带必要依赖的沙盒 |
| `.\package.cmd MyMod` | 把上一次构建的主 DLL 打包，覆盖 dist/MyMod.zip |
| `.\decompile.cmd Assembly-CSharp` | 首次安装本地 ilspycmd，输出到 .reference/decompiled |

## 项目和依赖

- 使用 VS Code 打开本目录，选择“终端 → 运行任务”。从已设置变量的终端启动编辑器，或在设置用户环境变量后重启编辑器。无需安装编辑器即可运行命令。
- 修改生成的 `Plugin.cs` 实现功能。同步维护项目版本和 `BepInPlugin` 版本。指定的 GUID 用于插件和 Harmony 标识，避免与其他项目重复。
- `Directory.Build.props` 统一编译设置。`Directory.Build.targets` 从用户游戏安装中只读解析 DLL。可在项目的 ItemGroup 中添加 `<PluginReference Include="KKAPI.dll" />`，路径相对于 `BepInEx/plugins`。本机依赖不会随项目自动打包。
- Framework 模式从本地读取 `KKAPI.dll`、`KK_BepisPlugins/ExtensibleSaveFormat.dll`、`KK_BepisPlugins/Sideloader.dll`，并在可用时复制 KKAPI.NativeHelper、SharpZipLib 和 XUnity.ResourceRedirector。其他依赖请在部署后自行放入沙盒副本。
- 仅对有权分析的本地程序集使用反编译工具。不要分发反编译结果、游戏文件、插件依赖或含个人信息的日志。

## 沙盒边界

每个项目和模式分别使用 `.sandbox/<项目>-<模式>/`。脚本复制游戏运行目录、加载器和 BepInEx 核心，使用独立的 UserData、配置及插件目录，复用 abdata 目录联接。游戏本身的系统设置及第三方组件可能仍共享外部状态。请勿在工作区、沙盒或插件输出目录使用自定义重定向。

默认 Clean 模式不复制游戏中的其他插件。沙盒启动后不会自动退出。再次部署前请关闭对应游戏，切换游戏或更新依赖后使用 `-Fresh`。脚本会保留旧副本，注意磁盘占用。初始化中断时先将未完成的沙盒目录改名归档。

`test.cmd` 默认查找显示名称与项目名相同的加载行。改名后可以使用 `-Marker "自定义初始化完成标记"`，并在插件初始化时写入相同日志。使用 `-TimeoutSec 180` 延长等待。启动失败或超时请检查窗口和日志，必要时手动退出。测试结束后先检查产物内容，再把自己开发的 Mod 交给其他人。

## 分发自己的开发框架副本

只从干净的框架来源重新打包。不要直接压缩日常工作区，特别是 `src/`、`.tools/`、`.sandbox/`、`.reference/`、`obj/`、`dist/`、本地配置和编辑器缓存。检查脚本和文档是否残留个人路径、游戏数据或凭据。

## 常驻调试沙盒

普通 `test.cmd` 保持不变。使用 `live.cmd` 时，框架将 `sandbox-tools/` 中的工具源码编译到 `obj/sandbox-tools/`，仅部署到 `.sandbox/<项目>-<模式>-Tools/`。这个目录有独立的配置、卡片和进程。工具需同时检测到 `.kit-ready` 与 `.kit-tools` 标记才工作。不要复制到正式游戏，也不要加载来源不明的热补丁。

### 启动与检查

```powershell
.\live.cmd MyMod start
.\live.cmd MyMod wait_title
.\live.cmd MyMod state
.\live.cmd MyMod plugins
.\live.cmd MyMod enter_maker -Sex female -Pose normal
.\live.cmd MyMod exit_maker
.\live.cmd MyMod quit
```

- `start` 构建并启动，检查 DevTestPlugin 的 Harmony 回调和 TestHarness 就绪标记。仍需核对自己项目的加载行和实际行为。只部署不启动可用 `prepare`。普通 test.cmd 实例需要在游戏窗口手动确认退出。live.cmd 的 quit 会直接请求游戏保存配置并退出当前工具沙盒，先保存需要保留的编辑。已有进程先用 `state` 检查。串行发送命令，使用 `-TimeoutSec 180` 延长等待。
- 默认 `-Mode Clean`。依赖 KKAPI 时每条命令都带 `-Mode Framework`。首次部署后复用同一沙盒，更新依赖后可在启动时加 `-Fresh` 归档重建。仅画面或性能测试按需加 `-FullScreen4K`，用 `state` 核对实际分辨率。
- Maker 支持 `-Sex male` 和 `-Sex female`。默认 `-Pose normal`。仅在本地姿势列表包含相应资源时使用 `-Pose tpose`。若返回 tpose unavailable，Maker 可能已经打开，请检查状态并用 `reenter_maker -Pose normal` 恢复。

### 热补丁

```powershell
.\live.cmd MyMod new Probe
.\live.cmd MyMod reload Probe
.\live.cmd MyMod state
.\live.cmd MyMod unload Probe
```

在已启动的工具沙盒中执行。首条命令只执行一次，随后修改 `hot/Probe/Entry.cs`，重复 reload 即可。核对 `patches` 数量和工具沙盒根目录下的 `Probe.log`。可用 `unload_all` 卸载全部。热补丁只用于临时验证，主插件、原生 DLL 和启动阶段逻辑仍要重启。补丁自行清理线程、事件和外部资源。

### HCameraPresets

1. 先确认用户的游戏已提供 `BepInEx/plugins/LitJSON.dll`。退出原工具沙盒，执行 `.\live.cmd MyMod start -Camera`。不加该开关时只装自检与宿主。启动后相机面板默认隐藏。
2. 由用户在工具沙盒中提供可用的测试卡，分别放在 `UserData/chara/female/target.png` 和 `UserData/chara/male/testm.png`。等待标题后运行 `.\live.cmd MyMod enter_h`，另有 `exit_h` 和 `reenter_h`。框架不提供卡片，也不会自动读取用户的卡库。
3. 进入场景后按左 Ctrl + 左 Shift + K 打开面板。Save current view 保存机位，Camera 编号恢复视角。机位保存在工具沙盒的 `UserData/HCameraPresets/CameraPresets.json`。
4. Screenshot PNG 保存窗口截图。录像需自行准备支持 H.264 的 FFmpeg，放到框架根目录 `.tools/ffmpeg/ffmpeg.exe`，或将沙盒内 `BepInEx/config/org.kkmodkit.hcamerapresets.cfg` 的 Video 分组 FFmpeg 项设为程序绝对路径后重启。面板开启时按左 Ctrl + 左 Shift + R 开始或停止。
5. 截图、MP4 和逐帧 CSV 位于工具沙盒的 `UserData/HCameraPresets/Videos/`。窗口录制请保持游戏在前台，不遮挡或最小化。文件可能包含界面和个人信息，不随插件发布。录制收尾后再退出。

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

### 资源目录与调试约定

- 每个项目位于 `zipmods/项目名/`。只归档根清单和 abdata 下的资源，保留路径，采用无密码 ZIP 存储模式。禁止放入脚本、隐藏文件、目录联接、角色卡和非分发素材。check 校验清单、扩展名、非空内容和二进制文件头，build 再检查归档完整性及文件清单。PNG 文件头无法区分游戏卡片，必须人工核对内容。
- bundle 需要已激活的 Windows Unity 5.6.2f1。将项目 Assets 下的受支持资源及对应 .meta 复制到临时工程，生成单个 `abdata/小写guid/content.unity3d`。重复执行会覆盖这个文件。请保留有关联的 .meta 和依赖，避免重名。构建日志位于 obj 下的独立 unity 目录。已有复杂 Unity 工程时，直接导入其导出的包。
- 资源替换需匹配原包路径和资源名。新增项目按对应游戏列表格式编写 CSV，核实分类、ID、缩略图与包路径。框架不自动分配游戏 ID，也不生成对应服装骨骼、材质和专用加载器。扩展清单节点原样保留，所需额外加载器自行部署到沙盒。
- `zipmod.cmd Demo deploy` 只部署到 `.sandbox/Demo-Framework-Tools-Zipmod/mods/`。start 可加 -Camera 或 -Fresh。所有 live 命令加 -Zipmod，勿与同名插件沙盒混用。更新包前先退出游戏。remove 只删除本项目当前沙盒中的包，保留源码及 dist 产物。
- 核实资源读取时，示例可在热补丁 Start 中使用 `CommonLib.LoadAsset<TextAsset>("org.example.demo/content.unity3d", "hello", false, "")`，检查返回对象及 text。修改后重新运行 bundle 和 start。仅修改已有 abdata 时直接运行 start。

## 许可与依赖

框架源码、模板和随附的沙盒调试工具以 [MIT 许可证](LICENSE) 发布。游戏、第三方库、开发工具和用户素材各自适用原许可。请自行准备所需依赖，分发作品前核对素材授权。
