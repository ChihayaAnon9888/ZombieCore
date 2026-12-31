# ZombieCore API v1

入口为 [HordeApi](Source/HordeApi.cs)，命名空间为 `ZombieCore`。引用编译后的 `ZombieCore.dll` 和本机 Unturned 的 Unity 程序集。外部模块应在 ZombieCore 已加载、单人地图和本地角色就绪后调用。统一在 Unity 主线程上操作。一次只有一个尸群，调用者负责约定谁启动、谁停止。

## 最小接入

```csharp
var settings = new ZombieCore.Settings { Count = 800, Awake = 0, Respawn = false };
if (ZombieCore.HordeApi.TryStart(settings, out string reason))
    ZombieCore.HordeApi.Wake(100);
else
    UnityEngine.Debug.LogWarning(reason);
```

启动成功表示已开始准备。寻路异步完成，`Stats.Ready` 为 true 后可以查询个体。调用 API 时传入的是设置对象的副本，之后修改原对象不会改变正在运行的一局。聊天指令额外读取 [Settings.json](Module/ZombieCore/Settings.json)。[NorthGate.cs](Examples/NorthGate.cs) 是完整示例，`./Build.ps1 -Example` 会把它作为外部调用者编译一次。

## 控制与查询

除明确说明外，控制方法返回 bool。未运行、参数越界、规则计算期间重入、无效个体 ID 都可能返回 false。所有距离用米，时间用秒。位置是 Unity 世界坐标，二维点使用 X、Z。

| 方法或属性 | 含义 |
|---|---|
| `TryStart(settings, out error, rules = null)` | 启动并复制配置及规则。settings 为 null 时用内置值。重复启动不会顶掉上一局 |
| `Stop()`、`Pause(bool)` | 清场释放，或暂停模拟。暂停时仍可开枪，游戏时间、动画和伤害继续 |
| `Active`、`Configuration`、`Centre`、`Destination` | 运行标志、配置副本、网格中心、可选的引导点 |
| `SetCount(n)` | 增减名额，减少时先收回末尾个体，不算击杀。关闭补员时，已死亡名额仍保留 |
| `SetRespawn(bool)` | 打开后，已到期的空缺也可补齐 |
| `Wake(n = -1, noise = null)` | 按距噪声点由近到远唤醒，默认全部。正数为追加唤醒的数量，初始全醒模式下不会让其他个体睡回去 |
| `SetDestination(Vector3?)` | 引向范围内的世界坐标，期间不对玩家进行近战。传 null 恢复追击玩家 |
| `SetSpeed(v)`、`SetClimbScale(k)`、`SetDamageScale(k)` | 运行时批量改变移动速度、攀爬倍率、对玩家的近战伤害倍率。批量速度会覆盖单只速度 |
| `SetRenderDistances(detail, shadows)` | 调整精细模型和投影距离。适合根据帧耗自动降级 |
| `TryGround(xz, out ground)` | 读取当前网格采样的干燥地面，返回格心和高度。只反映最上层表面 |
| `TrySpawnAt(xz, waiting, out id)` | 增加一个名额并生成一只。遵守地形、空位、出生半径、距玩家至少 6 米和 AllowSpawn。waiting 受自动唤醒逻辑影响 |
| `TryGet(id, out zombie)` | 按 ID 查询当前活体。死亡、减少名额或停止后旧 ID 失效，补员有新 ID |
| `CopyLiving(list)` | 清空并填充调用者复用的 List&lt;ZombieInfo&gt;，返回数量。适合分批或定期查询 |
| `SetIndividual(id, health: 250, speed: 3f)` | 任选一项或同时设置。health 会同时重设当前血量和上限，范围 1–65535 |
| `WakeOne(id)`、`KnockDown(id, direction)` | 唤醒一只，或朝指定方向击落。向量只取方向 |
| `Damage(id, amount)` | 对一只施加正整数伤害，经过 IncomingDamage。返回是否实际扣血 |
| `Blast(at, radius)` | 只处理本尸群，按遮挡衰减并扰动支撑。半径大于 0 且不超过 75，返回击杀数 |

## 钩子与事件

将 `new Rules { ... }` 作为 `TryStart` 的第三个参数传入。规则在当前模拟步骤内同步执行，应只读输入并返回结果。避免在钩子中调用写操作、分配大对象或抛出异常。生成筛选和移动评分每帧可能被调用很多次。

| 字段 | 输入和返回值 |
|---|---|
| `Centre`、`Street` | 可选 Vector2。默认以玩家为中心，用出生环内可用地面的中位高度估算街面。高墙可在墙外指定 Street |
| `AllowSpawn` | 候选格心 Vector3 → bool，用于限定出生和补员区 |
| `MoveScore` | 当前个体、相邻候选坐标、原分数 → 修改后的分数。越高越优先，返回负无穷可排除该格 |
| `IncomingDamage` | 当前个体、原始整数伤害 → 实际伤害。适用于命中、API 伤害、爆炸。返回 0 免疫本次扣血 |
| `MeleeDamage` | 攻击者、经过伤害倍率后的浮点值 → 给玩家的伤害。最大 255。全局倍率为 0 时直接跳过 |

`HordeApi.Changed += Handler` 订阅 `void Handler(Change kind, ZombieInfo info)`。帧末按发生顺序发出 Started、Spawned、Damaged、Killed 和 Stopped。开始和停止的快照为默认值。致死只发 Killed，移除名额或清场不算击杀。回调可以调用控制接口，产生的新通知留到下一轮。卸载时用 `-=` 解除订阅。订阅者抛出异常会被移除。

快照包含 `Id`、`Position`、`State`、`Health`、`Maximum`、`Rank` 和 `Speed`。Rank 从底层的 0 开始。State 可取 Waiting、Moving、Stacked、Climbing、Indoors、Falling、Dead。通知是事件发生时的快照，操作前可用 TryGet 确认个体仍存活。

## 参数表

| Settings 字段 | 默认值 | 范围或作用 |
|---|---|---|
| Count / Awake | 600 / −1 | 名额 1–10000。Awake 为 −1 时全醒，0 时待命，1–10000 作为参与追击的目标人数，受近身和受击等影响 |
| Health | 0 | 0 继承地图第一种僵尸的生命值，也可指定 1–65535 |
| WakeOnHit / NoticeRadius | true / 7 | 受伤全体唤醒。自动察觉半径 0–75。关闭两者后，受到伤害的个体和被挤压的个体仍可能醒来 |
| Respawn / RespawnDelay | false / 3 | 尸体落定并转入回收后再等 0–600 秒，视空位补员 |
| SpawnMin / SpawnMax | 14 / 72 | 内圈 6–72，外圈至少比内圈大 2，至多 74。后续补员优先选外圈隐蔽位置 |
| GroundTolerance | 4 | 出生点与街面的最大高差 0.1–50 |
| Speed / ClimbScale | 5.5 / 1 | 跑速 0.1–15 米每秒，攀爬倍率 0.1–4 |
| DamageScale / Reach | 1 / 1.7 | 近战倍率 0–10，出手半径 0.5–4 |
| AttackInterval / HitInterval | 1.3 / 0.3 | 单只出手间隔 0.5–30，有轻微随机变化。尸群对玩家连续命中的最小间隔 0.05–30 |
| PileUp / Indoors / LongWall | true / true / false | 是否建大型尸堆、启动时扫描中心建筑内部、沿直墙选择攀爬点 |
| TwoSidesAt | 3200 | 2–10001。设为 10001 禁用双侧堆塔 |
| Load / Slim | 30 / 17 | 平均承载量 5–60，允许的高宽比 3–40 |
| Parallel | true | 允许多线程计算支撑位置和渲染数据。寻路另用后台任务 |
| Hitboxes / HitboxInterval | 96 / 0.05 | 本地命中体 8–160，重选间隔 0.01–0.5。调低数量或调长间隔会影响快速转枪时的命中 |
| ScanPerFrame / SpawnPerFrame | 300 / 60 | 每帧追加扫描格数 0–4096，0 只做初扫。初始摆放后增员和补位预算 1–500 |
| DetailDistance / ShadowDistance | 50 / 75 | 均为 0–160。低显存显卡启动时分别限制到 18、40 |

## 性能与源码入口

`Stats` 提供 Wanted、Living、Waiting、Killed、Slipped、Inside、Drawn、Hitboxes、Height、FirstPile、SecondPile、Paused、Ready、SimulationMs 和 DrawMs。两座塔的填充度为 0–1。Height 以街面为零点。Drawn 是视锥内提交数，包含绘制的尸体。DrawMs 是 CPU 提交时间，不代表 GPU 完成时间。读取 Waiting 需要遍历当前名额，建议每秒查询几次。

- 改寻路和地形采样看 `Field.cs`、`Rooms.cs` 和 `Indoors.cs`。
- 改人群决策、支撑和滑落看 `Horde.cs` 与 `Mountain.cs`。生成、补员及噪声传播见 `Waiting.cs`。
- 伤害、生命周期与快照见 `Control.cs` 和 `HordeApi.cs`。命中体和投掷物跟踪见 `Doubles.cs`。
- 多线程、动画贴图、远近模型和尸体见 `Team.cs`、`Moves.cs`、`Crowd.cs`、`Dead.cs` 与 `Unity/Assets/Crowd.shader`。
