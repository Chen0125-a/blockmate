# Blockmate

一个住在 Windows 桌面边缘的方块伙伴。抓住手臂或腿，它会随着重心摆动；松手后会落地、撑起身体，再继续活动。想自己画衣服，可以打开随软件安装的原生皮肤工作室。

![橘子连帽衫在 Blockmate 工作室中的正面与背面](docs/preview.png)

**[下载安装程序 · Windows x64](https://github.com/Chen0125-a/blockmate/releases/download/v0.6.1-alpha/Blockmate-0.6.1-alpha-Setup-x64.exe)**　·　[便携 ZIP、校验值和版本说明](https://github.com/Chen0125-a/blockmate/releases/tag/v0.6.1-alpha)

## 第一次打开

1. 双击安装程序，选择位置。桌面快捷方式和开机自启可在安装时勾选。也可完整解压便携包，再运行 `Blockmate.exe`。
2. 左键按住角色的手臂或腿，轻提后松开。右键角色可选择坐姿或「靠边探头」。探头时，右键选择「返回」即可回到桌面。通知区域图标提供软件设置、显示和退出。
3. 从开始菜单打开「Blockmate · 皮肤工作室」。打开皮肤库可编辑之前的作品，点「穿上这件作品」应用。新作品可选男性或女性外观，女性款胸前最大前凸 1.5 个模型像素，原有 +2.0 作品保留原造型。

![身穿橘子连帽衫的实际桌宠靠边探头与返回](docs/peek.png)

## 只有一张参考图，也能做皮肤

在工作室右上角打开「创作帮助」。把参考图、创作说明和示例交给你自己的看图 AI。请它按正面补全侧背，并列出哪些地方是推测；拿到文件或 JSON 后先看四面，需要时在工作室里改色、落笔。

| 手里的东西 | 使用方法 |
| --- | --- |
| 一张角色照片、设定图或截图 | 用外部 AI 把特征翻译为分部位像素图，再回工作室预览 |
| `.blockskin` 或对应的 JSON | 工作室可校验、预览、保存和穿上，适合外部 AI 和玩家交换 |
| `.skinstudio` | 可编辑备份，保留当前图素、底稿和体型 |
| 64×64 / 128×128 经典宽臂皮肤 PNG | 按图集直接导入。PNG 只携带像素 |

[给外部 AI 的文件规范](tools/SkinStudio/creator/AI创作说明.md) · [可导入的分享示例](tools/SkinStudio/creator/海港信使.blockskin)

<details>
<summary>查看实际工作室和桌面设置</summary>

![在原生工作室编辑橘子连帽衫](docs/studio.png)

![设置页显示当前穿戴的橘子连帽衫](docs/settings.png)

</details>

## 反馈与开发

这是 Windows x64 Alpha。安装程序尚未签名。当前没有 macOS 安装包。作品保存在当前 Windows 用户的本机资料中。使用外部 AI 时，由你决定把哪些图发给哪个服务。

- [报告问题或提建议](https://github.com/Chen0125-a/blockmate/issues) · [贡献说明](CONTRIBUTING.md)
- [验证范围](docs/verification.md) · [构建步骤](BUILDING.md) · [版本变化](CHANGELOG.md) · [规划](ROADMAP.md) · [安全问题](SECURITY.md)

项目自有代码采用 [MIT](LICENSE)。第三方运行时与组件保留各自许可证，安装包在 `licenses` 中附带声明。用户作品的分享许可由作者决定。Blockmate 是独立项目，与 Mojang 和 Microsoft 无官方关联。
