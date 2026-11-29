# 在 Windows 上从源码构建

请用 Windows x64、Python 3.8 或更高版本、Pillow 10.4.0 和 Windows 的 .NET Framework 4.x。工作室与安装向导使用系统自带的 Framework 编译器。建议预留 8 GB 空间，首次构建需要联网。

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install Pillow==10.4.0
.\.venv\Scripts\python.exe build_release.py
```

构建脚本下载并核对归档指纹，在项目目录内展开工具链，通过 NuGet 锁文件还原依赖，调用 Godot 导入资源并导出 Windows 桌宠，再编译原生启动器、皮肤工作室和安装向导。最后解包 MSI，将安装文件与便携包逐项核对。首次执行不会安装桌宠或修改系统 PATH。完成后从 `build/Blockmate-*-win-x64` 取出安装程序、便携 ZIP 和 SHA-256 文件。便携包需完整解压，运行其中的 `Blockmate.exe`。

## 工具与源码

| 内容 | 版本或位置 | 来源 |
| --- | --- | --- |
| Godot .NET 编辑器与 Windows 导出模板 | 4.7.2 stable Mono | [Godot 官方构建](https://github.com/godotengine/godot-builds/releases/tag/4.7.2-stable) |
| .NET SDK | 10.0.401 Windows x64 | [Microsoft 发布清单](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json) |
| 安装包工具 WiX | 3.14.1 | [WiX 官方发行](https://github.com/wixtoolset/wix3/releases/tag/wix3141rtm) |
| 桌宠、物理、桌面交互 | `pet/src` | 入口场景为 `pet/Main.tscn`。发行配置由 `pet/project.godot` 与 `pet/override.cfg` 共同决定 |
| WinForms 皮肤工作室 | `tools/SkinStudio/native` | 使用 `Build-Launcher.ps1` 编译 |
| Windows 启动器、安装程序与分发工具 | `tools/distribution` | `package.py` 同时生成 Setup 和便携包 |

若已有依赖缓存，给 `--cache` 指定四份归档所在目录，文件名分别为 `godot.zip`、`templates.tpz`、`dotnet.zip`、`wix314.zip`。离线还原可用 `--feed` 指向包含项目依赖及 Windows runtime packs 的 NuGet 本地源。应使用 NuGet 官方签名版本，编辑器目录附带的同名 Godot nupkg 可能与锁文件指纹不同。仅构建桌宠宿主时使用 `--host-only`。

源码使用 [MIT](LICENSE)。程序分发包的 `licenses/` 收录 Godot、Jolt、.NET 和安装工具等第三方许可。用户自行导入的皮肤按原作者的许可使用。构建会生成安装时间信息等封装数据，比较两个产物时应分别核对文件内容与功能。

## 工作室回归

在 Windows 桌面会话中解压生成的便携包。执行 `powershell -File tests/Check-Studio.ps1 -Studio <解压目录>/Blockmate/SkinStudio.exe`。验证程序会在独立资料目录里打开工作室，复核创作示例、无效输入、保存、穿戴和窗口布局。
