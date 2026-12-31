# ZombieCore

[下载 Windows 模块 / Download v1.0.0](https://github.com/ChihayaAnon9888/ZombieCore/releases/download/v1.0.0/ZombieCore-v1.0.0.zip) · [开发者 API](API.md) · [示例代码](Examples/NorthGate.cs)

把 ZIP 中的 `Modules/ZombieCore` 放进游戏的 `Modules` 文件夹。启动单人游戏，在 PEI 等普通地图的聊天栏输入 `/zc start 600`。用 `/zc stop` 结束。

**Unturned · Single-player zombie simulation · API v1 · Windows**

An independent C# module for configurable hordes. Spawn, query and control individual zombies, override movement and damage rules, and profile the simulation. No map, campaign, equipment changes or dependency on ZombieTide. Type `/zc start 600` in single player. Run `./Pack.ps1 -Build` to build from source.

从 ZombieTide v1.6 中拆出的尸群模块。保留追击、成群唤醒、堆叠攀爬、进楼、受击、爆炸坍塌、批量渲染和近处命中体。新尸群与原版僵尸并存。默认不启动，不接管武器、玩家装备、地图、波次、过场或通关条件。无需安装 Demo。

[安装和指令](Install.md) · [开发者接口与配置](API.md) · [NorthGate 示例](Examples/NorthGate.cs) · [许可范围](NOTICE.md)

## 先试一局

把发行包中的 `Modules/ZombieCore` 放到游戏实际加载的模块目录。进入 PEI 等普通单人地图，找一片空地，在聊天框分次输入以下指令。

```text
/zc wait 600
/zc wake 60
/zc stats
/zc stop
```

要等开发者发令才进攻，将 `Settings.json` 中的 `Awake` 和 `NoticeRadius` 都设为 0，`WakeOnHit` 设为 false。想持续有僵尸补上，打开 `Respawn`。配置每次启动尸群时重读。

## 构建与验证

需要 Windows、PowerShell 7、Unturned 和 .NET SDK。已附上仅含自制着色器及材质的资源包，通常不需要安装 Unity。脚本尝试自动寻找 Steam 和 .NET SDK。找不到时设置 `UNTURNED_DIR` 到游戏根目录，`DOTNET_SDK` 到含 dotnet.exe 及 sdk 的目录。

```powershell
./Build.ps1 -Example
./Pack.ps1
```

第一个命令编译模块，再以独立程序集的方式编译示例。第二个命令生成 `dist/ZombieCore-v1.0.0.zip` 和 `dist/ZombieCore-v1.0.0-source.zip`。也可直接运行 `./Pack.ps1 -Build`。示例 DLL 不会放进玩家包。更改着色器后用 Unity 2022.3 运行 `./Build.ps1 -Shader`，可用 `UNITY_EDITOR` 指定 Unity.exe。

退出游戏后运行 `./Tests/Smoke.ps1`，使用独立的 PEI 副本和测试模块启动静音客户端。日志在 `Tests/Logs`，结果应以 `ok DONE` 结束。测试会临时链接本机游戏资源，测试模式的云写入转到内存。测试目录包含本机文件，不能上传。

- 用 `./Tests/Smoke.ps1 -Map '高楼地图的完整路径'` 检查 Demo 让行。
- 对同一命令加 `-Tower`，仅在测试副本里略过旧地图标记，检查万人堆塔、爆炸和补员。高楼地图来自独立 Demo 包，正常使用和默认 PEI 测试都不需要它。

## 适用范围

单人、单个局部战场。初次扫描约 153.6 米见方的地形，玩家离开中心任一水平方向 73 米时清场。上限一万只，地面、可用面积、筛选规则和硬件都会限制实际数量。桥下、悬挑结构和多层室内的路径可能不理想。需有僵尸数据表和支持计算着色器的显卡。

命中体优先分给近处及准星附近的个体。新尸群的生命、死亡、尸体和击杀事件独立处理，不计原生战利品、任务或经验。哨戒炮等只遍历原生僵尸列表的系统不会自动发现它们。对游戏组件结构的依赖见 [NOTICE](NOTICE.md)。

## Fork

公开入口是 `ZombieCore.HordeApi`。先用 `Settings` 和 `Rules`，需要改底层算法再修改 Source。做独立分支发布时请同步更改模块名、DLL 名、资源包名和打包脚本，避免同名装载。保留 [MIT 许可](LICENSE) 和适用的权利说明。
