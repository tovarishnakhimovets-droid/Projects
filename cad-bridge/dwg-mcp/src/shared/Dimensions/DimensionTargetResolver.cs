using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using System;
using Bimwright.Dwg.Plugin.Cad;

namespace Bimwright.Dwg.Plugin.Dimensions
{
    internal readonly struct RadialDimensionTarget
    {
        internal RadialDimensionTarget(string entityTypeName, CadPointInput center, double radius)
        {
            EntityTypeName = entityTypeName;
            Center = center;
            Radius = radius;
        }

        internal string EntityTypeName { get; }
        internal CadPointInput Center { get; }
        internal double Radius { get; }
    }

    internal static class DimensionTargetResolver
    {
        internal static RadialDimensionTarget ResolveForStep(Database db, Transaction tx, DimensionStep step)
        {
            string handle = step.Spec.entity_handle;
            if (handle == null) return default;
            if (!CadHandleResolver.TryResolve(db, handle, out var id, out var error))
                throw new ArgumentException(error);
            var source = tx.GetObject(id, OpenMode.ForRead);
            if (source.OwnerId != db.CurrentSpaceId || source.IsErased ||
                !(source is Circle || source is Arc))
                throw new ArgumentException("expected a local circle or arc in the current space: " + handle);
            var normal = source is Circle circle ? circle.Normal : ((Arc)source).Normal;
            if (!normal.IsParallelTo(Vector3d.ZAxis))
                throw new ArgumentException("circle or arc must be parallel to the WCS XY plane");
            if (!TryReadTarget(source, out var target, out error))
                throw new ArgumentException(error);
            if (target.Center.Z != step.LinePoint.Z)
                throw new ArgumentException("dimension_line_point must share the source elevation");
            if (!DimensionRequestValidator.TryValidateRadialDimensionGeometry(target.Center, target.Radius,
                step.LinePoint, out _, out error))
                throw new ArgumentException(error);
            if (source is Arc arc)
            {
                var p = DimensionRequestValidator.PointOnRadius(target.Center, step.LinePoint, target.Radius);
                var chord = new Point3d(p.X, p.Y, p.Z);
                if (arc.GetClosestPointTo(chord, false).DistanceTo(chord) > Math.Max(1e-8, target.Radius * 1e-9))
                    throw new ArgumentException("dimension direction misses the source arc");
            }
            return target;
        }

        internal static bool TryResolveRadialTarget(
            Database db,
            Transaction tx,
            string handle,
            out RadialDimensionTarget target,
            out string error)
        {
            target = default;
            error = null;

            if (!CadHandleResolver.TryResolve(db, handle, out var objectId, out error))
            {
                return false;
            }

            return TryReadTarget(tx.GetObject(objectId, OpenMode.ForRead), out target, out error);
        }

        private static bool TryReadTarget(DBObject dbObject, out RadialDimensionTarget target, out string error)
        {
            target = default;
            var entityTypeName = dbObject.GetType().Name;
            if (!DimensionRequestValidator.TryValidateRadialTargetType(entityTypeName, out error))
            {
                return false;
            }

            if (dbObject is Circle circle)
            {
                target = new RadialDimensionTarget(
                    entityTypeName,
                    ToCadPoint(circle.Center),
                    circle.Radius);
                return true;
            }

            if (dbObject is Arc arc)
            {
                target = new RadialDimensionTarget(
                    entityTypeName,
                    ToCadPoint(arc.Center),
                    arc.Radius);
                return true;
            }

            error = "entity_handle must resolve to a circle or arc";
            return false;
        }

        private static CadPointInput ToCadPoint(Autodesk.AutoCAD.Geometry.Point3d point)
            => new CadPointInput(point.X, point.Y, point.Z);
    }
}
