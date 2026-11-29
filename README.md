# Blockmate

穿橘色连帽衫的这位，刚才还被拎着一只脚，头朝下晃悠。落地摔了个跟头，它用手一撑，爬起来又溜达去了，好像刚才什么也没发生。

我原本只想在抖音上找只自己喜欢的桌宠，翻了一圈没遇到，就自己做了 Blockmate。到了你的桌面，它也可以穿上你最常穿的那件外套，连袖口那道白边都能一格一格画给它。

![橘子连帽衫在 Blockmate 工作室中的正面与背面](docs/preview.png)

**[下载 Blockmate 0.6.7 Alpha 安装程序 · Windows x64](https://github.com/Chen0125-a/blockmate/releases/download/v0.6.7-alpha/Blockmate-0.6.7-alpha-Setup-x64.exe)**　·　[便携 ZIP、校验值和版本说明](https://github.com/Chen0125-a/blockmate/releases/tag/v0.6.7-alpha)

## 第一次打开

1. 双击安装程序，选择位置。桌面快捷方式和开机自启可在安装时勾选。也可完整解压便携包，再运行 `Blockmate.exe`。
2. 左键按住角色的手臂或腿，轻提后松开。右键角色可选择坐姿或「靠边探头」。按住露出的头或手，朝屏幕内拖就能把它拉出来；右键选择「返回」可以自动回到原位。通知区域图标提供软件设置、显示和退出。
3. 从开始菜单打开「Blockmate · 皮肤工作室」。打开皮肤库可编辑之前的作品，点「穿上这件作品」应用。工作室「角色预览」上方可以直接切换男性或女性外观，女性款胸前最大前凸为 1.25 个模型像素；已有女性作品在新版中使用同一轮廓。

![身穿橘子连帽衫的实际桌宠靠边探头与返回](docs/peek.png)

想从头画，可以点工作室「绘制」旁的「从灰模新建」，或按 Ctrl+N。灰模用中性灰标出身体各面，外层透明。点「保存作品」可收进自己的皮肤库。

## 只有一张参考图，也能做皮肤

[看图制肤教程](docs/外部AI看图制肤.md) · [下载可直接发给 AI 的完整说明（TXT）](https://github.com/Chen0125-a/blockmate/releases/download/v0.6.7-alpha/Blockmate-AI-skin-guide.txt)

在皮肤工作室按 F1，点「复制给 AI 的说明」。在自己的看图 AI 中附上角色图，把说明粘贴到同一条消息，再一起发送。拿到 `.blockskin` 附件就下载后点「导入」，收到 JSON 就选「创作帮助 → 粘贴 AI 作品 → 预览」。如果只得到效果图，请它返回完整 JSON。

想保留脸和衣服上的特定图案，在 F1 中选「制作取样底稿…」，沿看得清的面点选四角。只露出局部的头甲或袖口可以直接附近照。0.6.7 的「复制补面要求」会带上完整文件格式以及每个部位的保留和待补清单，可连同图和底稿发进一个新 AI 对话。取得成品后，转到两侧与斜后方，看看纹样转角和装饰的左右位置。满意后点「保存新作品并穿上」，之后可在库中继续编辑。

| 手里的东西 | 使用方法 |
| --- | --- |
| 一张角色照片、设定图或截图 | 用外部 AI 把特征翻译为分部位像素图，再回工作室预览 |
| `.blockskin` 或对应的 JSON | 工作室可校验、预览、保存和穿上，适合外部 AI 和玩家交换 |
| 以 `.blockskin.zip` 结尾的下载附件 | 包内只有一份 .blockskin 时直接导入；多份作品先解压再选择 |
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
