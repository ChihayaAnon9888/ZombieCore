# ZombieCore · v1.0.0

适用于 Windows 版 Unturned 单人模式。退出游戏，把 `Modules/ZombieCore` 放进游戏的 `Modules` 目录。使用 `-ModulesPath` 时，改放在该参数指定的目录中。更新前保留自己改过的 Settings.json。

进入有僵尸种类的普通地图，例如 PEI，找一片开阔地。新尸群默认关闭。在聊天框输入以下指令。

| 指令 | 效果 |
|---|---|
| `/zc start 600` | 以当前位置为中心开始。省略数量会读取 Settings.json 中的 Count |
| `/zc wait 600` | 站好待命。默认靠近会惊动附近的僵尸，打中一只可唤醒全部 |
| `/zc wake 50` 或 `/zc wake` | 再唤醒一批，或叫醒全部 |
| `/zc count 1200` | 调整目标名额，范围 1–10000 |
| `/zc speed 4.5` | 修改全部及后续僵尸的跑速，范围 0.1–15 |
| `/zc damage 0` | 本尸群的近战伤害倍率设为零。输入 1 恢复正常倍率 |
| `/zc respawn on` 或 `off` | 开关死亡补员，默认关闭 |
| `/zc pause` 或 `/zc resume` | 暂停或继续 AI，仍可命中 |
| `/zc stats` | 查看存活、待命、击杀、最高位置及模拟和绘制提交耗时 |
| `/zc stop` | 清理本尸群并释放资源 |

修改 `Settings.json` 后先停止，再启动。地图和原生僵尸保持原有行为。玩家死亡、离开中心 X 或 Z 方向 73 米、退出地图都会清理本尸群。带 `ZombieTide.txt` 的 Demo 地图不注册本模块指令。

卸载时退出游戏后移走 ZombieCore 目录。
