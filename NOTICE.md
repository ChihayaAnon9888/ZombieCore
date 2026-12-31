# ZombieCore 文件来源

尸群模拟、动作和绘制代码从作者的 ZombieTide v1.6 工程独立拆出。核心算法的公开参考资料包括 Saber 在 GDC 2019 的演讲 [High Zombie Throughput in Modern Graphics](https://gpuopen.com/gdc-presentations/2019/gdc-2019-agtd4-high-zombie-throughput-in-modern-graphics.pdf)。项目不包含演讲材料或其游戏的源代码与资产。

zombiecore.bundle 由 Unity 使用本项目的 Crowd.shader 和材质生成。模型、衣服、声音和部分动作在运行时从用户的 Unturned 安装读取。独立命中体依赖当前版本的 Zombie 组件及其内部区域字段，游戏更新后需重新验证。发布包不附游戏程序集或反编译内容。

## 授权边界

原创部分采用 [MIT](LICENSE)，按仓库已有的作者署名 ChihayaAnon9888 发布。项目创意与设计由作者提出，代码和资产制作使用了生成式 AI。作者只在自己有权许可的范围内授权。保留版权声明及 MIT 许可全文即可依照该许可修改和再分发这些原创内容。

Unturned 及其名称、商标、程序、角色、原版物件、贴图、动画、音效等权利归 Smartly Dressed Games 或相应权利方。游戏、Unity 和 Steam 的内容与工具各自遵循原条款。这里的 MIT 许可不转授任何第三方权利。项目为非官方单人模组，未获官方背书。

请使用自己安装的游戏进行编译和运行。公开 fork 前检查实际文件清单，排除游戏 DLL、游戏本体资源、原版素材导出物、临时测试副本、个人设置和存档。发布到 Steam 时还需遵守 [SDG 用户协议](https://store.steampowered.com/eula/304930_eula_1) 与 [创意工坊条款和发布说明](https://docs.smartlydressedgames.com/en/latest/about/steam-workshop.html)。
