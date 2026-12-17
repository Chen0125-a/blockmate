# ![Blockmate · 把喜欢的角色，养在桌面上。](docs/preview.png)

<p align="center">
  <a href="https://github.com/Chen0125-a/blockmate/releases/download/v0.7.0-alpha/Blockmate-0.7.0-alpha-portable-x64.zip"><strong>下载 Windows x64 便携版 · 0.7.0 Alpha</strong></a>
 　·　<a href="https://github.com/Chen0125-a/blockmate/releases/tag/v0.7.0-alpha">版本说明与校验值</a>
 　·　<a href="#皮肤图鉴">皮肤图鉴</a>
 　·　<a href="#皮肤工作室">自己画一件</a>
</p>

鼠标挪到屏幕边上，一双眼睛跟着转了过来。你把它拎出来，它在半空晃了两下，落地摔了个跟头。等你回过神，它已经用手撑起身，穿着你昨晚画的那件外套，若无其事地走远了。

**Blockmate 是一只住在 Windows 桌面上的开源 3D 方块伙伴。** 我最初只是想在抖音上找一只自己喜欢的桌宠。翻了一圈没遇上，索性自己做了一只，也把画衣服的工具一起装进了软件里。

![橘子连帽衫从屏幕边缘探头，露出一只手，回到桌面后站稳](docs/peek.png)

## 第一次见面

1. 下载 [0.7.0 便携 ZIP](https://github.com/Chen0125-a/blockmate/releases/download/v0.7.0-alpha/Blockmate-0.7.0-alpha-portable-x64.zip)，**完整解压到新文件夹**，双击里面的 `Blockmate.exe`。已有旧版在运行时，请先保存画稿、关闭工作室，再从通知区域退出桌宠。
2. 试试拎起它的手，再试试拎住一条腿。抓的位置不同，身体就会换个方向摆动。横向甩出时，它会撞到屏幕边缘，落地后屈膝、撑地起身，再继续散步。
3. 想换身衣服，点任务栏通知区域的 **Blockmate 图标 → 设置 → 外观**。点「去换肤」可以直接穿库存作品。第一次来，点「打开工作室」试试下面的示例。

面向 **Windows 11 x64**，需要硬件图形加速。便携包随附桌宠运行时，启动器和工作室使用 Windows 内置的 .NET Framework 4.x。当前是未签名的预发行版，暂无 macOS 包。需要安装向导、快捷方式或自选安装位置，可以下载 [上一版 0.6.9 Alpha 安装程序](https://github.com/Chen0125-a/blockmate/releases/download/v0.6.9-alpha/Blockmate-0.6.9-alpha-Setup-x64.exe)。

## 皮肤图鉴

连帽衫背后的帽沿、跨过肩膀的红色包带、战甲背上的刻线，转过身才能看全。下面六件作品都由 Blockmate 工作室渲染，每组左边是正面，右边是背面。

![六件皮肤的正背面。第一排为橘子连帽衫、晴空花铃、绒雪兔信，第二排为蛛影战衣、赤金战甲、霜蓝逆瞳。](docs/wardrobe.png)

**想亲自试一次？** 下载 [海港信使 · 示例皮肤 JSON](https://github.com/Chen0125-a/blockmate/releases/download/v0.7.0-alpha/Blockmate-Sample.json)，在工作室点 **导入…**，选中下载的文件，转一圈看看，满意就点 **保存新作品并穿上**。下次可直接在皮肤库找到它。

图鉴是个人作品展示。下载包中不含这六件作品的源文件。可下载的「海港信使」另附[配色与逐面图案](tools/SkinStudio/creator/海港信使.blockskin)。

## 在桌面上陪你

| 想让它做什么 | 试试这样 |
| --- | --- |
| 在旁边坐一会儿 | 右键桌宠，选「双腿前伸坐」「单膝支起坐」或「双手后撑坐」。坐稳后，移动鼠标看它转头。 |
| 给正在做的事腾地方 | 站着时右键选「靠边探头」。想拉它出来，直接抓住露出的头或手往回拖，也可以右键选「返回」。 |
| 让它自己逛逛 | 站起来后开启「自主活动」。散步、停步和休息时都可以重新抓住它。 |
| 完全藏起来，或者退出 | 使用通知区域的 Blockmate 图标。那里还能打开设置、重新显示桌宠和管理登录时自动启动。 |

## 皮肤工作室

从一粒扣子开始就好。点预览中的衣服，左侧会打开那一面。在画布上移动鼠标，预览里的对应位置会亮起。画完第一笔，就能看见它穿在身上的样子。

![原生皮肤工作室。左侧放大编辑橘色帽子，中央实时预览，右侧调色。](docs/studio.png)

| 遇到的问题 | 工作室里怎么做 |
| --- | --- |
| 想从头画一件 | 按 `Ctrl+N` 从灰模新建。在角色预览上方选外观，按 `Ctrl+S` 存进自己的皮肤库。 |
| 腋下、腿内侧、下巴被挡住 | 点「展开接缝」，或点「摆姿势」抬手、分腿、转头。选好那一面再画，结束后点「复位」。 |
| 眼角只差一点点 | 对 64×64 画稿点「精细绘制」，生成 128×128 副本。原来的一格可以分成四格。 |
| 想在原版和改色版之间来回换 | 打开库中作品，改色后用「保存副本并穿上」。只想换已有作品时，直接在设置里换，工作室里的画稿会保留。 |
| 想送给朋友 | 打开作品，点「导出 JSON…」。朋友下载后直接导入。想保留编辑底稿，使用「导出作品备份…」。 |

<details>
<summary>查看「设置 → 外观」与支持的文件格式</summary>

![外观设置中显示当前穿戴的橘子连帽衫，可以去换肤或进入皮肤工作室。](docs/settings.png)

工作室支持 BlockSkin v1 的 `.json` 或 `.blockskin`、作品备份 `.skinstudio`、经典宽臂布局的 64×64 或 128×128 PNG，以及仅含一份皮肤 JSON 或 .blockskin 的 ZIP。普通角色照片和插画可用作参考图，直接穿戴需要符合布局的皮肤文件。

</details>

### 只有一张参考图，也能开始

1. 在工作室按 **F1**，点「复制提示词」，或[下载提示词 TXT](https://github.com/Chen0125-a/blockmate/releases/download/v0.7.0-alpha/Blockmate-AI-skin-guide.txt)。
2. 把提示词和你有权使用的参考图交给支持看图、生成文件的 AI，下载它返回的 **角色名.json**。
3. 回到工作室点「导入…」，检查正面、侧面、背面和接缝。满意后点「保存新作品并穿上」。

参考图没拍到的地方，AI 只能推测。可以把预览截图发回原对话，具体说出要改的地方，比如“左袖的蓝边再细一格，背面的包带接到右肩”。[完整教程](docs/外部AI看图制肤.md) · [文件规范与提示词](tools/SkinStudio/creator/AI创作说明.md)

## 这次更新了什么

**0.7.0 Alpha** 把鼠标轨迹、物理求解和画面刷新分开处理。抓取和动作过渡的刷新上限会随显示器调整，最高 120 帧。散步、静止和完全隐藏时分别降低刷新频率。工作室复用预览缓冲区，新增画布定位和设置页直接换肤。[完整更新记录](CHANGELOG.md)

<details>
<summary>查看本机记录、性能边界和已知问题</summary>

2026 年 12 月 17 日的 Windows x64 本机记录使用 RTX 4060 Laptop GPU、150% 缩放。七段抓持的引擎帧间隔 P95 为 8.65–9.12 ms，首次按下切入抓持仍需约 31–36 ms。帧间隔只描述引擎回调，不能直接换算成鼠标到屏幕的完整延迟。

同一张皮肤连续旋转 140 帧时，预览重绘 P95 从 4.96 ms 降到 4.50 ms。常驻抽样共 76 秒，其中第 10 到 70 秒的工作集从 175.0 MiB 到 179.5 MiB。长时间运行、休眠唤醒和多显示器热切换还需要更多实机记录。低精度、跳步明显的输入轨迹下也观察到抓点误差变大。

这次安装包校验遇到了 Windows Installer 1719 错误，因此 0.7.0 仅发布便携版。[查看采样口径和完整记录](docs/verification.md)

</details>

## 升级与作品安全

安装版与便携版共享当前 Windows 用户的本机资料。升级前先保存画稿，重要作品可另外导出备份。新版工作室首次打开会备份已有作品与穿戴数据。换电脑或恢复整库，可从 **文件 → 打开升级备份文件夹…** 找到按日期保存的副本。[恢复步骤与卸载说明](tools/distribution/quick-start.txt)

- 作品库和当前穿戴分别存放在 `%LOCALAPPDATA%\DesktopStevePet\StudioLibrary` 与 `%LOCALAPPDATA%\DesktopStevePet\Skins`。分享一件作品时发导出的 JSON 即可。
- 画皮肤、保存和换装都在本机完成。使用外部 AI 时，由你决定发送哪些图片和文件，请留意所选服务的数据处理规则。
- 在 PowerShell 中运行 `Get-FileHash .\Blockmate-0.7.0-alpha-portable-x64.zip -Algorithm SHA256`，可与[同版校验清单](https://github.com/Chen0125-a/blockmate/releases/download/v0.7.0-alpha/SHA256SUMS.txt)比对。

## 一起做 Blockmate

遇到桌宠闪动、抓取不跟手或文件打不开，欢迎[提交反馈](https://github.com/Chen0125-a/blockmate/issues)。请带上软件版本、Windows 版本、显示器缩放和复现步骤。发截图前请遮住账号和私人文件。[安全反馈](SECURITY.md) · [贡献指南](CONTRIBUTING.md) · [后续方向](ROADMAP.md)

<details>
<summary>开发者入口与源码构建</summary>

桌宠由 Godot .NET 与 Jolt 驱动。鼠标抓点进入物理求解，角色姿态交给渲染层，Windows 窗口跟随角色轮廓。独立的 WinForms 工作室负责皮肤绘制和保存，桌宠读取当前穿戴。

| 入口 | 从这里看 |
| --- | --- |
| [桌宠引擎](pet/src) | [抓取轨迹](pet/src/GripPath.cs)、[帧调度](pet/src/Probe.FramePacing.cs)、[落地起身](pet/src/LoopRecovery.cs)、[边缘探头](pet/src/Probe.EdgePeek.cs) |
| [原生工作室](tools/SkinStudio/native) | [编辑布局](tools/SkinStudio/native/StudioWorkspace.cs)、[三维预览](tools/SkinStudio/native/SkinView.cs)、[本地皮肤库](tools/SkinStudio/native/LibraryStore.cs) |
| [Windows 分发](tools/distribution) | 启动器、升级备份、安装向导与便携打包 |
| [验证记录](docs/verification.md) | [检查脚本](tests)、采样环境与尚未覆盖的场景 |

在 Windows x64 上安装 Python 3.8 或更高版本，使用系统 .NET Framework 4.x，预留约 8 GB 空间。首次构建需要联网。在仓库根目录使用 PowerShell 生成便携版。

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install Pillow==10.4.0
.\.venv\Scripts\python.exe build_release.py --host-only
.\.venv\Scripts\python.exe -c "import build_release as b; b.dependency('wix314.zip','wix314',b.WORK/'downloads')"
.\.venv\Scripts\python.exe tools/distribution/package.py --host work/host --wix work/toolchain/wix314 --portable-only
```

工具链版本、依赖缓存、安装包构建及校验见[构建说明](BUILDING.md)。

</details>

项目自有代码采用 [MIT 许可证](LICENSE)。Godot、Jolt、.NET 等第三方组件保留各自的许可，随包附在 `licenses/`。皮肤展示不授予角色或素材的再分发权，分享前请核对原作者许可。Blockmate 是独立项目，与 Mojang 或 Microsoft 无官方关联。
