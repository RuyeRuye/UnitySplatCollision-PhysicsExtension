using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SplatCollision.UnityPhysics.Tests
{
    public sealed class UnityPhysicsBackendTests
    {
        Scene scene;
        SplatUnityPhysicsBackend backend;
        CollisionContext context;
        GameObject owner;
        Mesh generatedMesh;

        [SetUp]
        public void Create()
        {
            scene = SceneManager.CreateScene("SplatCollision backend test", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            owner = Object("backend", Vector3.zero);
            backend = owner.AddComponent<SplatUnityPhysicsBackend>();
            context = new CollisionContext(); context.Register(backend);
        }

        GameObject Object(string name, Vector3 position)
        {
            var go = new GameObject(name); SceneManager.MoveGameObjectToScene(go, scene); go.transform.position = position; return go;
        }

        void Wall(Vector3 center, Vector3 size)
        {
            var collider = Object("wall", center).AddComponent<BoxCollider>(); collider.size = size;
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            context.Dispose();
            if (scene.IsValid()) yield return SceneManager.UnloadSceneAsync(scene);
            if (generatedMesh != null) UnityEngine.Object.Destroy(generatedMesh);
            yield return null;
        }

        static Mesh CubeMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(-.5f,-.5f,-.5f), new Vector3(-.5f,.5f,-.5f), new Vector3(.5f,.5f,-.5f), new Vector3(.5f,-.5f,-.5f), new Vector3(-.5f,-.5f,.5f), new Vector3(-.5f,.5f,.5f), new Vector3(.5f,.5f,.5f), new Vector3(.5f,-.5f,.5f) };
            mesh.triangles = new[] { 0,1,2,0,2,3,4,6,5,4,7,6,0,4,5,0,5,1,3,2,6,3,6,7,1,5,6,1,6,2,0,3,7,0,7,4 };
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }

        [Test]
        public void PrimitiveAndConvexMeshCandidatesProvideRealPenetration()
        {
            var sphere = Object("native sphere", Vector3.zero).AddComponent<SphereCollider>(); sphere.radius = .5f;
            var capsule = Object("native capsule", new Vector3(3, 0, 0)).AddComponent<CapsuleCollider>(); capsule.radius = .5f; capsule.height = 2;
            generatedMesh = CubeMesh();
            var mesh = Object("native convex mesh", new Vector3(6, 0, 0)).AddComponent<MeshCollider>(); mesh.sharedMesh = generatedMesh; mesh.convex = true;
            using var scope = context.BeginQuery();
            for (int i = 0; i < 3; i++)
            {
                var shape = new CollisionShape(new SvoVector3(3 * i + .55, 0, 0), .2);
                Assert.That(scope.QueryOverlap(shape, out bool overlap), Is.EqualTo(CollisionQueryStatus.Complete)); Assert.That(overlap, Is.True, "candidate " + i);
                var result = scope.Resolve(shape);
                Assert.That(result.Status, Is.EqualTo(CollisionQueryStatus.Complete)); Assert.That(result.Converged);
                Assert.That(result.Correction.X, Is.GreaterThan(.14));
            }
        }

        [Test]
        public void UnsupportedNonconvexCandidateNeverBecomesClearSpace()
        {
            generatedMesh = CubeMesh();
            var mesh = Object("unsupported nonconvex mesh", Vector3.zero).AddComponent<MeshCollider>(); mesh.sharedMesh = generatedMesh;
            using var scope = context.BeginQuery();
            var shape = new CollisionShape(new SvoVector3(.55, 0, 0), .2);
            Assert.That(scope.QueryOverlap(shape, out _), Is.EqualTo(CollisionQueryStatus.Unsupported));
            Assert.That(scope.Validate(shape, CollisionCapabilities.Correction), Is.EqualTo(CollisionQueryStatus.Unsupported));
            Assert.That(scope.Resolve(shape).Converged, Is.False);
        }

        [Test]
        public void NativeRayKeepsColliderIdentityAndContainingHitHasNoNormal()
        {
            Wall(Vector3.zero, Vector3.one);
            using var scope = context.BeginQuery();
            Assert.That(scope.Raycast(new CollisionRayRequest(new SvoVector3(0, 2, 0), new SvoVector3(0, -1, 0), 4), out var hit, out bool found), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(found); Assert.That(hit.Distance, Is.EqualTo(1.5).Within(1e-5)); Assert.That(hit.Feature, Is.InstanceOf<BoxCollider>());
            Assert.That(scope.GetNormal(hit, out var normal), Is.EqualTo(CollisionQueryStatus.Complete)); Assert.That(normal.Y, Is.GreaterThan(.99));
            Assert.That(scope.Raycast(new CollisionRayRequest(default, new SvoVector3(0, 1, 0), 4), out hit, out found), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(found); Assert.That(hit.Kind, Is.EqualTo(CollisionHitKind.Containing));
            Assert.That(scope.GetNormal(hit, out _), Is.EqualTo(CollisionQueryStatus.Unsupported));
        }

        [Test]
        public void NativeCornerUsesSeparateContactConstraints()
        {
            Wall(new Vector3(-.5f, 1, 0), new Vector3(1, 10, 10));
            Wall(new Vector3(1, -.5f, 0), new Vector3(10, 1, 10));
            Wall(new Vector3(1, 1, -.5f), new Vector3(10, 10, 1));
            using var scope = context.BeginQuery();
            var shape = new CollisionShape(new SvoVector3(.2, .2, .2), .2);
            var body = new SplatBodyMotor(); Assert.That(body.TryInitialize(scope, shape), Is.True, body.LastStatus.ToString());
            body.Velocity = new SvoVector3(-1, -2, -3);
            Assert.That(body.TryStep(scope, shape, .02, default), Is.True, body.LastStatus.ToString());
            Assert.That(body.Velocity.Length, Is.LessThan(1e-5));
            Assert.That(scope.QueryConstraints(shape, new CollisionContactConstraint[1], out _), Is.EqualTo(CollisionQueryStatus.BufferTooSmall));
        }

        [Test]
        public void SelfExclusionAndLiveRevisionCannotTurnIntoMisses()
        {
            var own = Object("own collider", Vector3.zero).AddComponent<SphereCollider>();
            using (var ignored = context.BeginQuery(new CollisionFilter(-1, own.gameObject)))
            {
                Assert.That(ignored.QueryOverlap(new CollisionShape(default, .2), out bool overlap), Is.EqualTo(CollisionQueryStatus.Complete)); Assert.That(overlap, Is.False);
            }
            using var scope = context.BeginQuery(); backend.NotifySceneChanged();
            Assert.That(scope.QueryOverlap(new CollisionShape(default, .2), out _), Is.EqualTo(CollisionQueryStatus.Stale));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ControllersIgnoreSelfAndChildrenButStillCollideWithExternalWalls(bool flying)
        {
            Wall(new Vector3(0, -.5f, 0), new Vector3(20, 1, 20));
            var host = Object("native controller host and wall", new Vector3(2, 2, 0));
            host.AddComponent<BoxCollider>().size = new Vector3(.5f, 6, 20);
            var actor = Object("driven rig", new Vector3(0, 1.5f, 0));
            actor.AddComponent<SphereCollider>().radius = 1;
            var child = Object("owned child collider", actor.transform.position + Vector3.down * .5f);
            child.transform.SetParent(actor.transform, true);
            child.AddComponent<BoxCollider>().size = Vector3.one * 1.5f;
            SvoMotionController controller = flying
                ? (SvoMotionController)host.AddComponent<SvoFlyController>()
                : host.AddComponent<SvoCharacterController>();
            controller.UpdateAutomatically = false;
            controller.AdjustSpawn = false;
            controller.Configure(drivenTransform: actor.transform);
            Assert.That(controller.TryInitialize(), Is.True, controller.LastError);
            Assert.That(controller.Tick(.02f), Is.True, controller.LastError);
            if (flying)
                Assert.That(((SvoFlyController)controller).Motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Engaged));
            else
                Assert.That(((SvoCharacterController)controller).Motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Engaged), "Held is not proof of native wall collision.");

            for (int i = 0; i < 180; i++)
            {
                if (flying)
                    ((SvoFlyController)controller).SetMoveInput(Vector3.right);
                else
                    ((SvoCharacterController)controller).SetMoveInput(Vector2.right);
                Assert.That(controller.Tick(1f / 60), Is.True, controller.LastError);
            }
            Assert.That(actor.transform.position.x, Is.GreaterThan(.5f), "Own colliders must not block movement.");
            Assert.That(actor.transform.position.x, Is.LessThanOrEqualTo(1.551f), "A same-layer wall on the detached host must still block.");
            Assert.That(host.transform.position, Is.EqualTo(new Vector3(2, 2, 0)));
            if (!flying)
                Assert.That(((SvoCharacterController)controller).Motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Engaged));
        }

        [Test]
        public void ClickFromInsideOwnedCollidersPicksOnlyExternalSurface()
        {
            var host = Object("click controller host", new Vector3(0, 0, 4));
            var actor = Object("click driven rig", Vector3.zero);
            actor.AddComponent<SphereCollider>().radius = 1;
            var child = Object("owned click child", Vector3.zero);
            child.transform.SetParent(actor.transform, false);
            child.AddComponent<BoxCollider>().size = Vector3.one * 2;
            var fly = host.AddComponent<SvoFlyController>();
            fly.UpdateAutomatically = false;
            fly.Configure(drivenTransform: actor.transform);
            var navigation = owner.AddComponent<SvoClickNavigation>();
            navigation.MarkerStyle.visible = false;
            navigation.Configure(fly);
            var ray = new Ray(Vector3.zero, Vector3.forward);
            Assert.That(navigation.TryNavigate(ray, 10), Is.False, "Self alone is not a target.");
            var wall = host.AddComponent<BoxCollider>();
            Assert.That(navigation.TryNavigate(ray, 10), Is.True, "The detached host collider is a valid target.");
            navigation.Cancel();
            host.transform.position = Vector3.zero;
            wall.size = Vector3.one * .25f;
            Assert.That(navigation.TryNavigate(ray, 10), Is.False, "External containing solids still require unsupported ExitSolid; never skip them.");
        }

        [Test]
        public void ShapePrecisionLimitsAreUnsupportedAndRecaptureInvalidatesOldScope()
        {
            using var old = context.BeginQuery(); using var current = context.BeginQuery();
            Assert.That(old.IsValid, Is.False);
            Assert.That(current.QueryOverlap(new CollisionShape(new SvoVector3(1e6, 0, 0), .01), out _), Is.EqualTo(CollisionQueryStatus.Unsupported));
            Assert.That(current.Raycast(new CollisionRayRequest(default, new SvoVector3(0, 1, 0), 2, true), out _, out _), Is.EqualTo(CollisionQueryStatus.Unsupported));
        }
    }
}
