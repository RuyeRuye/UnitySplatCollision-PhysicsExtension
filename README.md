# Splat Collision Unity Physics Extension

An optional **0.3.0** UPM extension for [Unity Splat Collision](https://github.com/RuyeRuye/UnitySplatCollision). It exposes a selected PhysicsScene through the base collision-query contract. It is not a standalone SVO importer, full physics engine or Rigidbody replacement. Target: Unity **6000.3**, tested with **6000.3.21f1**.

[中文说明](README.zh-CN.md) · [License](LICENSE.md) · [Base runtime API](https://github.com/RuyeRuye/UnitySplatCollision#runtime-api)

## Install

1. Install the base package **0.3.0+** from its [repository](https://github.com/RuyeRuye/UnitySplatCollision).
2. Install this extension as a separate embedded/local UPM package: copy it to `Packages/SplatCollision.UnityPhysics/`, or use **Install package from disk** and select its `package.json`. Preserve `.meta` files.
3. The declared dependencies are the base package and Unity Physics module. Without this extension, the base package still supports SVO roaming and SplatBody without PhysicsModule references.

| Identity | Value |
| --- | --- |
| Package Manager name | Splat Collision Unity Physics Extension |
| Package ID | `io.github.ruyeruye.splat-collision.unity-physics` |
| Assembly / namespace | `SplatCollision.UnityPhysics` |
| Component | `SplatUnityPhysicsBackend` |

Repository links identify the **base** project, not a separately published extension download URL. The base package's ThirdParty notices and PORTING.md describe the pinned SuperSplat Viewer algorithms; this package adapts Unity Physics rather than replacing those algorithms.

## Minimal use

Add and enable one **SplatUnityPhysicsBackend** in the scene whose PhysicsScene should participate. It registers automatically with the same default service as enabled SvoCollider sources. No per-Collider adapter or Manager scene object is needed; existing Walk, Fly and SplatBody components query the combined environment.

- **One backend per PhysicsScene, not per scene.** Ordinary additive scenes share the default PhysicsScene and collectively need only one backend.
- `Configure(PhysicsScene)` selects another loaded scene's physics world. Duplicate ownership or an unavailable world is rejected; inspect `LastError`. `SelectedScene` reports the selected world.
- This provides environment queries only. It does not drive Rigidbody integration or make Rigidbody collide with SVO.

From Play-mode business code, if the target PhysicsScene has no backend yet:

```csharp
using SplatCollision;
using SplatCollision.UnityPhysics;
using UnityEngine;

// environmentObject is in the intended loaded scene.
var backend = environmentObject.AddComponent<SplatUnityPhysicsBackend>();
var context = SplatCollisionManager.Default.Context;
using var scope = context.BeginQuery(new CollisionFilter(-1, actor)); // actor is a GameObject
var status = scope.Raycast(new CollisionRayRequest(
    new SvoVector3(0, 3, 0), new SvoVector3(0, -1, 0), 10),
    out var hit, out bool found);
if (status == CollisionQueryStatus.Complete && found)
{
    Collider nativeSource = hit.Feature as Collider; // SVO hits use a different Feature type.
}
```

This is a method-body fragment with business-owned `environmentObject` and `actor` (using directives go at file scope). Always dispose scopes. Only **Complete + found=false** is a complete miss; inspect Status before using outputs. Position correction, strict residuals and velocity contacts are distinct capabilities; Resolve also needs Converged and complete tolerance evidence.

## Supported queries and filtering

Motion shapes are spheres/capsules. Environment candidates support **BoxCollider, SphereCollider, CapsuleCollider and convex MeshCollider**.

| Operation / policy | Contract |
| --- | --- |
| Raycast | Actual hit Collider identity; a contained origin is a Containing hit, not a fabricated surface normal |
| Shape queries | Position correction, strict native penetration residual and individual velocity-contact constraints |
| Layers / triggers | Actual Collider layers; triggers excluded by default, included only by filter |
| Owner exclusion | GameObject/Component owners exclude Colliders on that object and descendants; parent Colliders are not included |
| Unsupported candidates | Nonconvex MeshCollider, TerrainCollider and other unsupported candidates return Unsupported, not clear space |
| Solid exit / CCD | ExitSolid and exact CCD are not implemented |

Walk/Fly and click picking pass **`DrivenTransform.gameObject`** as owner, independent of backend. An empty Driven Transform uses the controller host; an explicit target can be on a different GameObject. SplatBody passes its own GameObject. Put self Colliders on or below the driven object; its ancestors and a detached Controller host remain candidates. Controllers declare identity; this backend interprets the hierarchy rule without searching for a character. Custom queries must pass their owner explicitly. SVO keeps its source-component identity rule; this is not a global hierarchy filter.

Clicks originating inside self can still pick an external surface. An origin inside a non-owner native solid still requires unsupported ExitSolid and is rejected; self exclusion never means skipping arbitrary containing obstacles.

## Synchronization and lifetime

Queries are synchronous and float-based. Capture calls **Physics.SyncTransforms** and invalidates older captures of this backend. Do not hold a scope across frames, await/yield, simulation, registration changes or geometry/Transform mutations. A second capture makes an older native scope Stale. `NotifySceneChanged()` explicitly invalidates existing scopes when a custom system changes/simulates the native world; end the old operation and capture a new scope afterward. This is not a retained or thread-safe physics snapshot.

On the tested Unity version, penetration queries need enabled proxies in the **selected PhysicsScene**. The backend creates hidden trigger sphere/capsule query proxies far from ordinary geometry, excludes all simulation pairs and unconditionally removes them from its own queries. Disable releases them. No user layer or global collision matrix is changed. Other custom native queries that include triggers and reach that distant location must also ignore these proxies.

## Precision and bounded storage

- Native tolerance: `2e-5 + 8 * floatMachineEpsilon * worldMagnitude`.
- Tolerance above 5% of motion radius, or values that cannot be represented safely, returns Unsupported. Large-world/small-shape queries are not silently treated as clear.
- Internal native buffers grow from 32 to 4096; a full maximum buffer returns BufferTooSmall, never a truncated complete result.

These are implementation limits, not Inspector tuning controls. Incomplete results never prove clearance. This adapter does not add arbitrary SVO capsule axes, general convex motion shapes or exact native/SVO continuous collision.

## Development and verification

With Unity Test Framework installed, run **SplatCollision.UnityPhysics.Tests.UnityPhysicsBackendTests** in PlayMode. It covers supported penetration, unsupported candidates, contacts/corners, filtering, precision, revisions, real Walk/Fly self-and-child exclusion with external obstacles, and native click picking. The base package separately retains a PhysicsScene feasibility-test assembly.

Read the base [runtime API](https://github.com/RuyeRuye/UnitySplatCollision#runtime-api) for scope disposal, statuses, movement and Placement boundaries, and its ThirdParty/PORTING.md for algorithm attribution/implementation limits. Passing these tests does not certify every Collider configuration, target platform or Player build; executed results belong in the consuming project's validation record.
