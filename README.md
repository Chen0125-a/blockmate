# Blockmate

穿橘色连帽衫的这位，刚才还被拎着一只脚，头朝下晃悠。落地摔了个跟头，它用手一撑，爬起来又溜达去了，好像刚才什么也没发生。

我原本只想在抖音上找只自己喜欢的桌宠，翻了一圈没遇到，就自己做了 Blockmate。到了你的桌面，它也可以穿上你最常穿的那件外套，连袖口那道白边都能一格一格画给它。

![橘子连帽衫在 Blockmate 工作室中的正面与背面](docs/preview.png)

**[下载 Blockmate 0.6.9 Alpha 安装程序 · Windows x64](https://github.com/Chen0125-a/blockmate/releases/download/v0.6.9-alpha/Blockmate-0.6.9-alpha-Setup-x64.exe)**　·　[便携 ZIP、校验值和版本说明](https://github.com/Chen0125-a/blockmate/releases/tag/v0.6.9-alpha)

## 第一次打开

1. 双击安装程序，选择位置。桌面快捷方式和开机自启可在安装时勾选。也可完整解压便携包，再运行 `Blockmate.exe`。
2. 左键按住角色的手臂或腿，轻提后松开。右键角色可选择坐姿或「靠边探头」。按住露出的头或手，朝屏幕内拖就能把它拉出来；右键选择「返回」可以自动回到原位。通知区域图标提供软件设置、显示和退出。
3. 从开始菜单打开「Blockmate · 皮肤工作室」。打开皮肤库可编辑之前的作品，点「穿上这件作品」应用。工作室「角色预览」上方可以直接切换男性或女性外观，女性款胸前最大前凸为 1.25 个模型像素；已有女性作品在新版中使用同一轮廓。

![身穿橘子连帽衫的实际桌宠靠边探头与返回](docs/peek.png)

想从头画，可以点工作室「绘制」旁的「从灰模新建」，或按 Ctrl+N。灰模用中性灰标出身体各面，外层透明。点「保存作品」可收进自己的皮肤库。

## 只有一张参考图，也能做皮肤

1. 打开右上角 **创作手册**（F1），点 **复制提示词**。
2. 把提示词和角色参考图一起发给能生成文件的看图 AI，下载它给你的 **.json 皮肤文件**。
3. 回到工作室点 **导入…**，选中刚下载的文件。预览满意后点 **保存新作品并穿上**。

想分享自己画的皮肤，从 **皮肤库** 打开它，点 **导出 JSON…**。朋友用同一个「导入…」就能试穿，你也可以把这份文件交给 AI 改下一版。

[看图制肤教程](docs/外部AI看图制肤.md) · [下载给 AI 的提示词（TXT）](https://github.com/Chen0125-a/blockmate/releases/download/v0.6.9-alpha/Blockmate-AI-skin-guide.txt)

工作室也可导入已有的 `.blockskin`、`.skinstudio`、64×64 或 128×128 的经典宽臂皮肤 PNG，以及只含一件皮肤 JSON 或 .blockskin 的 ZIP。

<details>
<summary>查看实际工作室和桌面设置</summary>

![在原生工作室编辑橘子连帽衫](docs/studio.png)

![设置页显示当前穿戴的橘子连帽衫](docs/settings.png)

</details>

## 升级时保留自己的作品

升级前先保存画稿。新版安装程序会先备份已有的皮肤库和当前穿戴，逐个文件校验，通过后才更新软件。使用便携版时，新版工作室首次打开也会先备份已有作品。要找回作品或搬到另一台电脑，可从「文件 → 打开升级备份文件夹…」找到按日期保存的副本。[备份与恢复](tools/distribution/quick-start.txt)

## 反馈与开发

这是 Windows x64 Alpha。安装程序尚未签名。当前没有 macOS 安装包。作品保存在当前 Windows 用户的本机资料中。使用外部 AI 时，由你决定把哪些图发给哪个服务。

- [报告问题或提建议](https://github.com/Chen0125-a/blockmate/issues) · [贡献说明](CONTRIBUTING.md)
- [验证范围](docs/verification.md) · [构建步骤](BUILDING.md) · [版本变化](CHANGELOG.md) · [规划](ROADMAP.md) · [安全问题](SECURITY.md)

项目自有代码采用 [MIT](LICENSE)。第三方运行时与组件保留各自许可证，安装包在 `licenses` 中附带声明。用户作品的分享许可由作者决定。Blockmate 是独立项目，与 Mojang 和 Microsoft 无官方关联。
