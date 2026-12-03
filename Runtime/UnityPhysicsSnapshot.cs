using System;
using UnityEngine;

namespace SplatCollision.UnityPhysics
{
    // Native scene queries cannot be copied into an immutable numerical tree. Revision checks bound a synchronous operation.
    internal sealed class UnityPhysicsSnapshot : CollisionProviderSnapshot
    {
        readonly SplatUnityPhysicsBackend source;
        Collider[] colliders = new Collider[32];
        RaycastHit[] rays = new RaycastHit[32];
        const int MaximumCapacity = 4096;

        internal UnityPhysicsSnapshot(SplatUnityPhysicsBackend source) { this.source = source; }

        public override long Revision => source != null ? source.Revision : -1;

        public override CollisionQueryStatus Status => source != null && source.Ready ? CollisionQueryStatus.Complete : CollisionQueryStatus.Unavailable;

        public override CollisionBounds Bounds => default;

        public override int Layer => -1;

        public override CollisionCapabilities Capabilities => base.Capabilities | CollisionCapabilities.Constraints;

        public override double ContactMargin => .0002;

        static Vector3 F(SvoVector3 v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        static SvoVector3 D(Vector3 v) => new SvoVector3(v.x, v.y, v.z);

        static QueryTriggerInteraction Triggers(in CollisionFilter filter) => filter.IncludeTriggers ? QueryTriggerInteraction.Collide : QueryTriggerInteraction.Ignore;

        bool Excluded(Collider collider, in CollisionFilter filter)
        {
            if (collider == null || collider == source.Sphere || collider == source.Capsule) 
                return true;
            if (filter.IgnoreOwner is GameObject go) 
                return collider.transform.IsChildOf(go.transform);
            if (filter.IgnoreOwner is Component component) 
                return collider == component || collider.transform.IsChildOf(component.transform);
            return ReferenceEquals(collider, filter.IgnoreOwner);
        }

        // Avoid pretending every PhysX shape has the same penetration/containment semantics.
        static bool Supported(Collider collider) => collider is BoxCollider || collider is SphereCollider || collider is CapsuleCollider || collider is MeshCollider mesh && mesh.convex;

        static double Tolerance(in CollisionShape shape)
        {
            double magnitude = Math.Max(1, Math.Max(Math.Abs(shape.Center.X), Math.Max(Math.Abs(shape.Center.Y), Math.Abs(shape.Center.Z))) + shape.Radius + shape.HalfSegment);
            return 2e-5 + 8 * 1.1920928955078125e-7 * magnitude;
        }

        CollisionQueryStatus Gather(in CollisionShape shape, in CollisionFilter filter, out int count)
        {
            count = 0;
            if (Status != CollisionQueryStatus.Complete)
                return Status;
            if (!shape.IsValid) 
                return CollisionQueryStatus.InvalidInput;
            if (Math.Abs(shape.Center.X) > float.MaxValue / 16 || Math.Abs(shape.Center.Y) > float.MaxValue / 16 || Math.Abs(shape.Center.Z) > float.MaxValue / 16 || shape.Radius + shape.HalfSegment > float.MaxValue / 16 || Tolerance(shape) > shape.Radius * .05) 
                return CollisionQueryStatus.Unsupported;
            var delta = F(shape.Axis * shape.HalfSegment); var center = F(shape.Center);
            while (true)
            {
                count = shape.HalfSegment == 0
                    ? source.SelectedScene.OverlapSphere(center, (float)shape.Radius, colliders, filter.LayerMask, Triggers(filter))
                    : source.SelectedScene.OverlapCapsule(center - delta, center + delta, (float)shape.Radius, colliders, filter.LayerMask, Triggers(filter));
                if (count < colliders.Length) 
                    return CollisionQueryStatus.Complete;
                if (colliders.Length == MaximumCapacity) 
                    return CollisionQueryStatus.BufferTooSmall;
                Array.Resize(ref colliders, Math.Min(MaximumCapacity, colliders.Length * 2));
            }
        }

        Collider Proxy(in CollisionShape shape, out Quaternion rotation)
        {
            rotation = Quaternion.identity;
            if (shape.HalfSegment == 0) 
            { 
                source.Sphere.radius = (float)shape.Radius; 
                return source.Sphere; 
            }
            source.Capsule.radius = (float)shape.Radius;
            source.Capsule.height = (float)(2 * (shape.HalfSegment + shape.Radius));
            rotation = Quaternion.FromToRotation(Vector3.up, F(shape.Axis));
            return source.Capsule;
        }

        CollisionQueryStatus Measure(in CollisionShape shape, in CollisionFilter filter, Span<CollisionContactConstraint> contacts, bool collect, out double depth, out SvoVector3 normal, out int written)
        {
            depth = 0; 
            normal = default; 
            written = 0;
            var status = Gather(shape, filter, out int count);
            if (status != CollisionQueryStatus.Complete) 
                return status;
            var proxy = Proxy(shape, out var rotation);
            for (int i = 0; i < count; i++)
            {
                var collider = colliders[i];
                if (Excluded(collider, filter)) 
                    continue;
                if (!Supported(collider)) 
                    return CollisionQueryStatus.Unsupported;
                if (!Physics.ComputePenetration(proxy, F(shape.Center), rotation, collider, collider.transform.position, collider.transform.rotation, out var direction, out float distance) || distance <= 0) 
                    continue;
                var n = D(direction).Normalized;
                if (distance > depth) 
                { 
                    depth = distance; 
                    normal = n; 
                }
                if (!collect) 
                    continue;
                bool duplicate = false;
                for (int j = 0; j < written; j++) 
                    if (SvoVector3.Dot(contacts[j].Normal, n) > 1 - 1e-8) 
                    {
                        duplicate = true; 
                        break; 
                    }
                if (duplicate) 
                    continue;
                if (written == contacts.Length) 
                    return CollisionQueryStatus.BufferTooSmall;
                contacts[written++] = new CollisionContactConstraint(n);
            }
            return CollisionQueryStatus.Complete;
        }

        public override CollisionQueryStatus ValidateShape(in CollisionShape shape, in CollisionFilter filter, CollisionCapabilities required)
        {
            var status = base.ValidateShape(shape, filter, required);
            if (status != CollisionQueryStatus.Complete) 
                return status;
            status = Gather(shape, filter, out int count);
            if (status != CollisionQueryStatus.Complete) 
                return status;
            for (int i = 0; i < count; i++)
                if (!Excluded(colliders[i], filter) && !Supported(colliders[i])) 
                    return CollisionQueryStatus.Unsupported;
            return CollisionQueryStatus.Complete;
        }

        public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap)
        {
            var status = Measure(shape, filter, Span<CollisionContactConstraint>.Empty, false, out double depth, out _, out _);
            overlap = depth > 0; return status;
        }

        public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction)
        {
            var status = Measure(shape, filter, Span<CollisionContactConstraint>.Empty, false, out double depth, out var normal, out _);
            correction = normal * depth; return status;
        }

        public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual)
        {
            var status = Measure(shape, filter, Span<CollisionContactConstraint>.Empty, false, out double depth, out _, out _);
            residual = status == CollisionQueryStatus.Complete ? new CollisionResidual(depth > 0 ? CollisionResidualState.Overlapping : CollisionResidualState.Clear, depth, Tolerance(shape)) : default;
            return status;
        }

        public override CollisionQueryStatus QueryConstraints(in CollisionShape shape, in CollisionFilter filter, Span<CollisionContactConstraint> contacts, out int count)
        {
            var band = new CollisionShape(shape.Center, shape.Radius + Tolerance(shape) * 2, shape.Axis, shape.HalfSegment);
            return Measure(band, filter, contacts, true, out _, out _, out count);
        }

        public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found)
        {
            hit = default; found = false;
            if (Status != CollisionQueryStatus.Complete) 
                return Status;
            if (!ray.IsValid) 
                return CollisionQueryStatus.InvalidInput;
            if (ray.ExitSolid) 
                return CollisionQueryStatus.Unsupported;
            // Native rays ignore colliders containing the origin; detect that case explicitly.
            var probe = new CollisionShape(ray.Origin, Math.Max(.001, Tolerance(new CollisionShape(ray.Origin, .001)) * 32));
            var status = Gather(probe, filter, out int candidates);
            if (status != CollisionQueryStatus.Complete) 
                return status;
            for (int i = 0; i < candidates; i++)
            {
                var collider = colliders[i];
                if (Excluded(collider, filter)) continue;
                if (!Supported(collider)) 
                    return CollisionQueryStatus.Unsupported;
                var closest = collider.ClosestPoint(F(ray.Origin));
                if ((closest - F(ray.Origin)).sqrMagnitude != 0) continue;
                hit = new CollisionHit { Point = ray.Origin, Distance = 0, Kind = CollisionHitKind.Containing, Feature = collider };
                found = true; 
                return CollisionQueryStatus.Complete;
            }
            int count;
            while (true)
            {
                count = source.SelectedScene.Raycast(F(ray.Origin), F(ray.Direction), rays, (float)ray.MaxDistance, filter.LayerMask, Triggers(filter));
                if (count < rays.Length) break;
                if (rays.Length == MaximumCapacity) return CollisionQueryStatus.BufferTooSmall;
                Array.Resize(ref rays, Math.Min(MaximumCapacity, rays.Length * 2));
            }
            for (int i = 0; i < count; i++)
            {
                var candidate = rays[i];
                if (Excluded(candidate.collider, filter)) 
                    continue;
                if (!Supported(candidate.collider)) 
                    return CollisionQueryStatus.Unsupported;
                if (found && candidate.distance >= hit.Distance) 
                    continue;
                hit = new CollisionHit { Point = D(candidate.point), Distance = candidate.distance, Normal = D(candidate.normal).Normalized, HasNormal = true, Feature = candidate.collider };
                found = true;
            }
            return CollisionQueryStatus.Complete;
        }

        public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal)
        {
            normal = default;
            if (Status != CollisionQueryStatus.Complete) 
                return Status;
            if (!(hit.Feature is Collider collider) || collider == null) 
                return CollisionQueryStatus.Stale;
            if (!hit.HasNormal || hit.Kind == CollisionHitKind.Containing) 
                return CollisionQueryStatus.Unsupported;
            normal = hit.Normal; 
            return CollisionQueryStatus.Complete;
        }
    }
}
