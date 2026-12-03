using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    public struct EdgeCache {
        public float2 point;
        public float absDistance;
        public float aDomainDistance;
        public float bDomainDistance;
        public float aPerpendicularDistance;
        public float bPerpendicularDistance;
    }

    public interface IEdgeSelector<TSelector, TDist>
        where TSelector : unmanaged, IEdgeSelector<TSelector, TDist>
        where TDist : unmanaged {
        void Reset(in float2 p);
        void AddEdge(ref EdgeCache cache, in EdgeSegment prevEdge, in EdgeSegment edge, in EdgeSegment nextEdge);
        void Merge(in TSelector other);
        TDist GetDistance();
        float ResolveDistance(in TDist d);
    }

    public struct TrueDistanceSelector : IEdgeSelector<TrueDistanceSelector, float> {
        const float distanceDeltaFactor = 1.001f;
        SignedDistance minDistance;
        float2 p;

        public void Reset(in float2 p) {
            minDistance = SignedDistance.negativeInfinity;
            float delta = distanceDeltaFactor * length(p - this.p);
            minDistance.distance += MathUtils.NonZeroSign(minDistance.distance) * delta;
            this.p = p;
        }

        public void AddEdge(ref EdgeCache cache, in EdgeSegment prevEdge, in EdgeSegment edge, in EdgeSegment nextEdge) {
            float delta = distanceDeltaFactor * length(p - cache.point);
            if (cache.absDistance - delta <= abs(minDistance.distance)) {
                SignedDistance distance = edge.GetSignedDistance(p, out _);
                if (distance < minDistance)
                    minDistance = distance;
                cache.point = p;
                cache.absDistance = abs(distance.distance);
            }
        }

        public void Merge(in TrueDistanceSelector other) {
            if (other.minDistance < minDistance)
                minDistance = other.minDistance;
        }

        public float GetDistance() => minDistance.distance;
        public float ResolveDistance(in float d) => d;
    }

    /// Helper shared by PerpendicularDistanceSelector and MultiDistanceSelector.
    public struct PerpendicularDistanceSelectorCore {
        const float DistanceDeltaFactor = 1.001f;
        SignedDistance minTrueDistance;
        float minNegativePerpendicularDistance;
        float minPositivePerpendicularDistance;
        EdgeSegment nearEdge;
        float nearEdgeParam;
        bool initialized;

        public void Reset(in float delta) {
            if (!initialized) {
                minTrueDistance = new SignedDistance(-float.MaxValue, 0f);
                initialized = true;
            }
            minTrueDistance.distance += MathUtils.NonZeroSign(minTrueDistance.distance) * delta;
            minNegativePerpendicularDistance = -abs(minTrueDistance.distance);
            minPositivePerpendicularDistance = abs(minTrueDistance.distance);
            nearEdge = default;
            nearEdgeParam = 0f;
        }

        public bool IsEdgeRelevant(in EdgeCache cache, in float2 p) {
            float delta = DistanceDeltaFactor * length(p - cache.point);
            return (
                cache.absDistance - delta <= abs(minTrueDistance.distance) ||
                abs(cache.aDomainDistance) < delta ||
                abs(cache.bDomainDistance) < delta ||
                (cache.aDomainDistance > 0 && (cache.aPerpendicularDistance < 0 ?
                    cache.aPerpendicularDistance + delta >= minNegativePerpendicularDistance :
                    cache.aPerpendicularDistance - delta <= minPositivePerpendicularDistance)) ||
                (cache.bDomainDistance > 0 && (cache.bPerpendicularDistance < 0 ?
                    cache.bPerpendicularDistance + delta >= minNegativePerpendicularDistance :
                    cache.bPerpendicularDistance - delta <= minPositivePerpendicularDistance))
            );
        }

        public void AddEdgeTrueDistance(EdgeSegment edge, SignedDistance distance, float param) {
            if (distance < minTrueDistance) {
                minTrueDistance = distance;
                nearEdge = edge;
                nearEdgeParam = param;
            }
        }

        public void AddEdgePerpendicularDistance(float distance) {
            if (distance <= 0 && distance > minNegativePerpendicularDistance)
                minNegativePerpendicularDistance = distance;
            if (distance >= 0 && distance < minPositivePerpendicularDistance)
                minPositivePerpendicularDistance = distance;
        }

        public void Merge(in PerpendicularDistanceSelectorCore other) {
            if (!other.initialized) return;
            if (!initialized) {
                minTrueDistance = new SignedDistance(-float.MaxValue, 0f);
                initialized = true;
            }
            if (other.minTrueDistance < minTrueDistance) {
                minTrueDistance = other.minTrueDistance;
                nearEdge = other.nearEdge;
                nearEdgeParam = other.nearEdgeParam;
            }
            if (other.minNegativePerpendicularDistance > minNegativePerpendicularDistance)
                minNegativePerpendicularDistance = other.minNegativePerpendicularDistance;
            if (other.minPositivePerpendicularDistance < minPositivePerpendicularDistance)
                minPositivePerpendicularDistance = other.minPositivePerpendicularDistance;
        }

        public float ComputeDistance(in float2 p) {
            float minDistance = minTrueDistance.distance < 0 ?
                minNegativePerpendicularDistance :
                minPositivePerpendicularDistance;
            if (nearEdge.type != EdgeSegmentType.Invalid) {
                SignedDistance distance = minTrueDistance;
                nearEdge.DistanceToPerpendicularDistance(ref distance, p, nearEdgeParam);
                if (abs(distance.distance) < abs(minDistance))
                    minDistance = distance.distance;
            }
            return minDistance;
        }

        public SignedDistance TrueDistance => minTrueDistance;

        public static bool GetPerpendicularDistance(ref float distance, in float2 ep, in float2 edgeDir) {
            float ts = dot(ep, edgeDir);
            if (ts > 0) {
                float pd = MathUtils.Cross(ep, edgeDir);
                if (abs(pd) < abs(distance)) {
                    distance = pd;
                    return true;
                }
            }
            return false;
        }
    }

    public struct PerpendicularDistanceSelector : IEdgeSelector<PerpendicularDistanceSelector, float> {
        const float DistanceDeltaFactor = 1.001f;
        PerpendicularDistanceSelectorCore core;
        float2 p;

        public void Reset(in float2 p) {
            float delta = DistanceDeltaFactor * length(p - this.p);
            core.Reset(delta);
            this.p = p;
        }

        public void AddEdge(ref EdgeCache cache, in EdgeSegment prevEdge, in EdgeSegment edge, in EdgeSegment nextEdge) {
            if (core.IsEdgeRelevant(in cache, p)) {
                SignedDistance distance = edge.GetSignedDistance(p, out float param);
                core.AddEdgeTrueDistance(edge, distance, param);
                cache.point = p;
                cache.absDistance = abs(distance.distance);

                float2 ap = p - edge.Point(0);
                float2 bp = p - edge.Point(1);
                float2 aDir = edge.Direction(0).NormalizeAllowZero();
                float2 bDir = edge.Direction(1).NormalizeAllowZero();
                float2 prevDir = prevEdge.Direction(1).NormalizeAllowZero();
                float2 nextDir = nextEdge.Direction(0).NormalizeAllowZero();
                float add = dot(ap, (prevDir + aDir).NormalizeAllowZero());
                float bdd = -dot(bp, (bDir + nextDir).NormalizeAllowZero());
                if (add > 0) {
                    float pd = distance.distance;
                    if (PerpendicularDistanceSelectorCore.GetPerpendicularDistance(ref pd, ap, -aDir))
                        core.AddEdgePerpendicularDistance(pd = -pd);
                    cache.aPerpendicularDistance = pd;
                }
                if (bdd > 0) {
                    float pd = distance.distance;
                    if (PerpendicularDistanceSelectorCore.GetPerpendicularDistance(ref pd, bp, bDir))
                        core.AddEdgePerpendicularDistance(pd);
                    cache.bPerpendicularDistance = pd;
                }
                cache.aDomainDistance = add;
                cache.bDomainDistance = bdd;
            }
        }

        public void Merge(in PerpendicularDistanceSelector other) => core.Merge(other.core);

        public readonly float GetDistance() => core.ComputeDistance(p);

        public readonly float ResolveDistance(in float d) => d;
    }

    public struct MultiDistanceSelector : IEdgeSelector<MultiDistanceSelector, float3> {
        const float DistanceDeltaFactor = 1.001f;
        public PerpendicularDistanceSelectorCore r, g, b;
        public float2 p;

        public void Reset(in float2 p) {
            float delta = DistanceDeltaFactor * length(p - this.p);
            r.Reset(delta);
            g.Reset(delta);
            b.Reset(delta);
            this.p = p;
        }

        public void AddEdge(ref EdgeCache cache, in EdgeSegment prevEdge, in EdgeSegment edge, in EdgeSegment nextEdge) {
            if (((edge.color & EdgeColor.Red) == 0 || !r.IsEdgeRelevant(in cache, p)) &&
                ((edge.color & EdgeColor.Green) == 0 || !g.IsEdgeRelevant(in cache, p)) &&
                ((edge.color & EdgeColor.Blue) == 0 || !b.IsEdgeRelevant(in cache, p)))
                return;
            SignedDistance distance = edge.GetSignedDistance(p, out float param);
            if ((edge.color & EdgeColor.Red) != 0) r.AddEdgeTrueDistance(edge, distance, param);
            if ((edge.color & EdgeColor.Green) != 0) g.AddEdgeTrueDistance(edge, distance, param);
            if ((edge.color & EdgeColor.Blue) != 0) b.AddEdgeTrueDistance(edge, distance, param);
            cache.point = p;
            cache.absDistance = abs(distance.distance);

            float2 ap = p - edge.Point(0);
            float2 bp = p - edge.Point(1);
            float2 aDir = edge.Direction(0).NormalizeAllowZero();
            float2 bDir = edge.Direction(1).NormalizeAllowZero();
            float2 prevDir = prevEdge.Direction(1).NormalizeAllowZero();
            float2 nextDir = nextEdge.Direction(0).NormalizeAllowZero();
            float add = dot(ap, (prevDir + aDir).NormalizeAllowZero());
            float bdd = -dot(bp, (bDir + nextDir).NormalizeAllowZero());
            if (add > 0) {
                float pd = distance.distance;
                if (PerpendicularDistanceSelectorCore.GetPerpendicularDistance(ref pd, ap, -aDir)) {
                    pd = -pd;
                    if ((edge.color & EdgeColor.Red) != 0) r.AddEdgePerpendicularDistance(pd);
                    if ((edge.color & EdgeColor.Green) != 0) g.AddEdgePerpendicularDistance(pd);
                    if ((edge.color & EdgeColor.Blue) != 0) b.AddEdgePerpendicularDistance(pd);
                }
                cache.aPerpendicularDistance = pd;
            }
            if (bdd > 0) {
                float pd = distance.distance;
                if (PerpendicularDistanceSelectorCore.GetPerpendicularDistance(ref pd, bp, bDir)) {
                    if ((edge.color & EdgeColor.Red) != 0) r.AddEdgePerpendicularDistance(pd);
                    if ((edge.color & EdgeColor.Green) != 0) g.AddEdgePerpendicularDistance(pd);
                    if ((edge.color & EdgeColor.Blue) != 0) b.AddEdgePerpendicularDistance(pd);
                }
                cache.bPerpendicularDistance = pd;
            }
            cache.aDomainDistance = add;
            cache.bDomainDistance = bdd;
        }

        public void Merge(in MultiDistanceSelector other) {
            r.Merge(other.r);
            g.Merge(other.g);
            b.Merge(other.b);
        }

        public float3 GetDistance() => float3(
            r.ComputeDistance(p),
            g.ComputeDistance(p),
            b.ComputeDistance(p)
        );

        public readonly float ResolveDistance(in float3 d) => MathUtils.Median(d.x, d.y, d.z);

        public readonly SignedDistance TrueDistance() {
            SignedDistance dist = r.TrueDistance;
            if (g.TrueDistance < dist) dist = g.TrueDistance;
            if (b.TrueDistance < dist) dist = b.TrueDistance;
            return dist;
        }
    }

    public struct MultiAndTrueDistanceSelector : IEdgeSelector<MultiAndTrueDistanceSelector, float4> {
        MultiDistanceSelector selector;

        public void Reset(in float2 p) => selector.Reset(in p);

        public void AddEdge(ref EdgeCache cache, in EdgeSegment prevEdge, in EdgeSegment edge, in EdgeSegment nextEdge) =>
            selector.AddEdge(ref cache, in prevEdge, in edge, in nextEdge);

        public void Merge(in MultiAndTrueDistanceSelector other) =>
            selector.Merge(in other.selector);

        public float4 GetDistance() {
            float3 md = selector.GetDistance();
            return float4(md, selector.TrueDistance().distance);
        }

        public readonly float ResolveDistance(in float4 d) => MathUtils.Median(d.x, d.y, d.z);
    }
}
