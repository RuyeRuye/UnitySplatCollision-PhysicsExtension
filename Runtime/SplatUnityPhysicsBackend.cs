using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SplatCollision.UnityPhysics
{
    /// <summary>One backend per selected PhysicsScene, not one component per Collider. Native query proxies are excluded from pairs and from backend queries.</summary>
    [DisallowMultipleComponent]
    public sealed class SplatUnityPhysicsBackend : MonoBehaviour, ICollisionProvider, ISplatCollisionParticipant
    {
        static readonly Dictionary<PhysicsScene, SplatUnityPhysicsBackend> owners = new Dictionary<PhysicsScene, SplatUnityPhysicsBackend>();
        PhysicsScene physics;
        bool selected, registered;
        GameObject proxyObject;
        SphereCollider sphere;
        CapsuleCollider capsule;
        SplatCollisionManager manager;
        UnityPhysicsSnapshot snapshot;
        long revision;

        public string LastError { get; private set; }

        public PhysicsScene SelectedScene => selected || registered ? physics : gameObject.scene.GetPhysicsScene();

        internal long Revision => revision;

        internal bool Ready => registered && isActiveAndEnabled && physics.IsValid() && sphere != null && capsule != null;

        internal SphereCollider Sphere => sphere;

        internal CapsuleCollider Capsule => capsule;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSession() => owners.Clear();

        public void Configure(PhysicsScene scene)
        {
            Unregister(); 
            physics = scene; 
            selected = true;
            if (isActiveAndEnabled && Application.isPlaying) 
                RegisterCollisionService(SplatCollisionManager.Default);
        }

        void OnEnable()
        {
            if (Application.isPlaying) 
                RegisterCollisionService(SplatCollisionManager.Default);
        }

        void OnDisable() => Unregister();

        public void RegisterCollisionService(SplatCollisionManager service)
        {
            if (!isActiveAndEnabled) 
                return;
            if (registered && ReferenceEquals(manager, service)) 
                return;

            Unregister();
            if (!selected) 
                physics = gameObject.scene.GetPhysicsScene();
            if (!physics.IsValid())
            { 
                LastError = "Selected PhysicsScene is unavailable.";
                return; 
            }
            if (owners.TryGetValue(physics, out var existing) && existing != null && existing != this)
            {
                LastError = "A backend already owns this PhysicsScene."; return;
            }
            var targetScene = gameObject.scene;
            if (targetScene.GetPhysicsScene() != physics)
            {
                targetScene = default;
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var candidate = SceneManager.GetSceneAt(i);
                    if (candidate.isLoaded && candidate.GetPhysicsScene() == physics) 
                    { 
                        targetScene = candidate; 
                        break; 
                    }
                }
            }
            if (!targetScene.IsValid()) 
            { 
                LastError = "No loaded scene owns the selected PhysicsScene."; 
                return; 
            }
            owners[physics] = this;
            // Unity 6000.3 ComputePenetration returned false across local PhysicsScenes in the real probe.
            proxyObject = new GameObject("SplatCollision query geometry") 
            { 
                hideFlags = HideFlags.HideInHierarchy 
            };
            SceneManager.MoveGameObjectToScene(proxyObject, targetScene);
            proxyObject.transform.position = new Vector3(0, -1000000, 0);

            sphere = proxyObject.AddComponent<SphereCollider>(); 
            sphere.isTrigger = true;
            sphere.excludeLayers = ~0;
            capsule = proxyObject.AddComponent<CapsuleCollider>();
            capsule.direction = 1; 
            capsule.isTrigger = true; 
            capsule.excludeLayers = ~0;
            Physics.SyncTransforms();
            snapshot ??= new UnityPhysicsSnapshot(this);
            manager = service; 
            registered = true; 
            revision++;
            service.Context.Register(this); 
            LastError = null;
        }

        void Unregister()
        {
            revision++;
            if (registered)
            {
                manager?.Context.Unregister(this);
                if (owners.TryGetValue(physics, out var owner) && owner == this) 
                    owners.Remove(physics);
            }
            registered = false; 
            manager = null;
            if (proxyObject != null)
            {
                if (Application.isPlaying) 
                    Destroy(proxyObject); 
                else 
                    DestroyImmediate(proxyObject);
            }
            proxyObject = null; 
            sphere = null; 
            capsule = null;
        }

        /// <summary>Use when explicitly mutating/simulating this PhysicsScene during a custom query operation. Existing scopes become Stale.</summary>
        public void NotifySceneChanged() => revision++;

        public CollisionProviderSnapshot Capture()
        {
            // A scope is synchronous and may not span simulation, transform mutation, or an await/yield.
            Physics.SyncTransforms(); 
            revision++;
            snapshot ??= new UnityPhysicsSnapshot(this);
            return snapshot;
        }
    }
}
