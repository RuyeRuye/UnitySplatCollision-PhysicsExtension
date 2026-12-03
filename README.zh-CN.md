# Splat Collision Unity Physics 扩展

[Unity Splat Collision](https://github.com/RuyeRuye/UnitySplatCollision) 的可选 **0.3.0** UPM 扩展，把指定 PhysicsScene 接入基础包查询契约。它不是独立 SVO 导入器、完整物理引擎或 Rigidbody 替代品。目标 Unity **6000.3**，实测版本 **6000.3.21f1**。

[English](README.md) · [许可](LICENSE.md) · [基础包运行时 API](https://github.com/RuyeRuye/UnitySplatCollision#runtime-api)

## 安装

1. 先从[基础包仓库](https://github.com/RuyeRuye/UnitySplatCollision)安装基础包 **0.3.0+**。
2. 将扩展作为独立 embedded/local UPM 包安装：放入 `Packages/SplatCollision.UnityPhysics/`，或通过 **Install package from disk** 选择本扩展的 `package.json`。保留 `.meta`。
3. 声明的依赖为基础包和 Unity Physics 模块。不装扩展时，基础包仍可使用 SVO 漫游与 SplatBody，不引用 PhysicsModule。

| 标识 | 值 |
| --- | --- |
| Package Manager 显示名 | Splat Collision Unity Physics Extension |
| 包 ID | `io.github.ruyeruye.splat-collision.unity-physics` |
| 程序集 / 命名空间 | `SplatCollision.UnityPhysics` |
| 后端组件 | `SplatUnityPhysicsBackend` |

仓库链接指向**基础项目**，不表示扩展已有独立下载地址。基础包的 ThirdParty 声明和 PORTING.md 说明固定的 SuperSplat Viewer 算法；本包适配 Unity Physics，不替换那些算法。

## 最小使用

在需要参与查询的 PhysicsScene 对应场景中添加并启用一个 **SplatUnityPhysicsBackend**，自动注册到与 SvoCollider 相同的默认服务。不需每个 Collider 的适配组件或 Manager 场景物体；已有 Walk、Fly 和 SplatBody 查询组合环境。

- **每个 PhysicsScene 一个后端，不是每个场景一个。** 普通 additive 场景共享默认 PhysicsScene，合计只需一个。
- `Configure(PhysicsScene)` 选择其他已加载场景的物理世界；重复占用或无效世界会被拒绝，通过 `LastError` 诊断，`SelectedScene` 返回当前选择。
- 这里只提供环境查询，不驱动原生 Rigidbody 积分，也不让 Rigidbody 自动与 SVO 碰撞。

若目标 PhysicsScene 尚无后端，可从 Play 中的业务代码创建：

```csharp
using SplatCollision;
using SplatCollision.UnityPhysics;
using UnityEngine;

// environmentObject 位于目标已加载场景。
var backend = environmentObject.AddComponent<SplatUnityPhysicsBackend>();
var context = SplatCollisionManager.Default.Context;
using var scope = context.BeginQuery(new CollisionFilter(-1, actor)); // actor 为 GameObject
var status = scope.Raycast(new CollisionRayRequest(
    new SvoVector3(0, 3, 0), new SvoVector3(0, -1, 0), 10),
    out var hit, out bool found);
if (status == CollisionQueryStatus.Complete && found)
{
    Collider nativeSource = hit.Feature as Collider; // SVO 的 Feature 类型不同。
}
```

这是方法体片段，environmentObject/actor 由业务提供，using 指令放文件顶部。Scope 必须释放；仅 **Complete + found=false** 是完整未命中，解释输出前先判断状态。位置修正、严格残留、速度接触约束是不同能力；Resolve 还需 Converged 与完整容差证据。

## 支持查询与过滤

运动形状为球/胶囊，环境候选支持 **BoxCollider、SphereCollider、CapsuleCollider、convex MeshCollider**。

| 操作 / 策略 | 契约 |
| --- | --- |
| Raycast | 保留实际 Collider 身份；实心起点为 Containing，不伪造表面法线 |
| 形状查询 | 位置修正、严格原生穿透残留、逐接触速度约束 |
| Layer / trigger | 按实际 Collider 的 layer；默认排除 trigger，filter 可显式包含 |
| Owner 排除 | GameObject/Component 排除自身物体及子物体 Collider，不扩大到父级 |
| 未支持候选 | 非凸 MeshCollider、TerrainCollider 等返回 Unsupported，不当净空 |
| 实心出口 / CCD | 不支持 ExitSolid，不提供精确 CCD |

Walk/Fly 与点击拾取无论后端均声明 **`DrivenTransform.gameObject`** 为 owner。Driven Transform 留空时使用控制器宿主，也可以显式指定其他物体。Body 声明自身 GameObject。自有 Collider 应放在被驱动对象或其子层级；祖先及分开挂载的 Controller 宿主仍可被命中。Controller 声明身份，后端解释层级规则，不自行寻找角色。自定义查询须显式传 owner；SVO 仍按来源组件身份解释，不是全局层级过滤。

从自体内部发出的点击仍可选外部表面；起点处于非 owner 原生实体内部时仍需不支持的 ExitSolid，拾取被拒绝，不会跳过任意包含起点的障碍。

## 同步与生命周期

查询同步且使用 float。Capture 调用 **Physics.SyncTransforms**，并使本后端更早捕获的 scope 失效。Scope 不跨帧、await/yield、模拟、注册变更或几何/Transform 修改；再次捕获后旧原生 scope 返回 Stale。自定义系统修改/模拟世界时可调用 `NotifySceneChanged()` 显式失效旧 scope，结束原操作后重新捕获；这不是可长期持有或线程安全的物理快照。

实测 Unity 版本要求穿透查询代理在**选定 PhysicsScene 内启用**。后端在远离普通几何处创建隐藏 trigger 球/胶囊代理，排除全部模拟配对，并始终从自身查询剔除；禁用时释放。不占用用户 layer、不改全局碰撞矩阵。其他自定义原生查询若包含 trigger 且可达该远处位置，也须忽略这些代理。

## 精度与有界存储

- 原生容差：`2e-5 + 8 * floatMachineEpsilon * worldMagnitude`。
- 容差超运动半径的 5%，或值无法安全表示时返回 Unsupported，不把大世界/小形状的精度不足当净空。
- 内部缓冲由 32 增长至 4096；最大缓冲仍满返回 BufferTooSmall，不截断后宣称完成。

这些是内部实现边界，不是 Inspector 调参项。不完整结果不证明净空，也不新增任意朝向 SVO 胶囊、通用凸运动形状或精确 native/SVO 连续碰撞。

## 开发与验证

安装 Unity Test Framework 后，在 PlayMode 运行 **SplatCollision.UnityPhysics.Tests.UnityPhysicsBackendTests**：覆盖支持/不支持候选、穿透、墙角接触、过滤、精度、版本失效、真实 Walk/Fly 的自体/子体排除与外部阻挡、原生点击。基础包另保留独立 PhysicsScene 可行性测试程序集。

Scope 释放、状态、运动与 Placement 边界见基础包[运行时 API](https://github.com/RuyeRuye/UnitySplatCollision#runtime-api)，算法归属与实现限制见其 ThirdParty/PORTING.md。测试通过不认证所有 Collider 配置、平台和 Player 构建；实际执行结果记在使用本包的工程验证记录中。
