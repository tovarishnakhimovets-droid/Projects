using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Bimwright.Dwg.Plugin.Annotation;
using Bimwright.Dwg.Plugin.Cad;
using Bimwright.Dwg.Plugin.Drawing;
using Newtonsoft.Json.Linq;
using static Bimwright.Dwg.Plugin.Annotation.LeaderFormatNative;

namespace Bimwright.Dwg.Plugin.Handlers
{
    public sealed class SetLeaderFormatHandler : IAcadCommand
    {
        public string Name => "set_leader_format";
        public string Description => "Apply guarded formatting to existing native MLeader entities.";
        public CommandSchema Schema => CommandSchemas.SetLeaderFormat;

        public CommandResult Execute(Document doc, JToken parameters)
        {
            if (!LeaderFormatRequest.TryParse(parameters, out var input, out var error))
                return CommandResult.Fail(error);
            if (!LineweightTargetPreflight.TryCheckDrawing(doc, out error))
                return CommandResult.Fail(error);

            var db = doc.Database;
            bool commitStarted = false;
            try
            {
                CheckDrawing(doc, input);
                using (var tx = input.DryRun
                    ? (Transaction)db.TransactionManager.StartOpenCloseTransaction()
                    : db.TransactionManager.StartTransaction())
                {
                    var targets = new List<Target>();
                    foreach (var change in input.Changes)
                    {
                        Require(CadHandleResolver.TryResolve(db, change.Handle, out var id, out error), error);
                        Require(!id.IsErased && !id.IsEffectivelyErased, "leader is erased: " + change.Handle);
                        var leader = tx.GetObject(id, OpenMode.ForRead) as MLeader;
                        Require(leader != null, "object is not an MLeader: " + change.Handle);
                        Require(tx.GetObject(leader.OwnerId, OpenMode.ForRead) is BlockTableRecord owner && owner.IsLayout &&
                            !owner.IsDependent && !owner.IsFromExternalReference && !owner.IsFromOverlayReference,
                            "MLeader must belong directly to a local model or layout: " + change.Handle);
                        Require(LineweightTargetPreflight.TryCheckEntity(tx, leader, out error), error);
                        var plan = Prepare(leader, change.Format);
                        Require(change.Expected.Matches(plan.Before), "expected MLeader formatting or arrow conflict: " + change.Handle);
                        var textPlan = LeaderTextFormatNative.Prepare(leader, change.TextFormat, db, tx, plan.After.text,
                            removeUnderline: change.Format?.Underline == false);
                        targets.Add(new Target(change, leader, plan, textPlan, ProtectedProperties(leader)));
                    }

                    bool apply = !input.DryRun && targets.Any(target => target.WouldChange);
                    if (apply)
                    {
                        foreach (var target in targets.Where(target => target.WouldChange))
                        {
                            target.Leader.UpgradeOpen();
                            Require(target.Leader.IsWriteEnabled, "MLeader is read-only: " + target.Change.Handle);
                        }
                        CheckDrawing(doc, input);
                        foreach (var target in targets)
                        {
                            var actual = Describe(target.Leader);
                            Require(actual != null && target.Plan.Before.Matches(actual) &&
                                target.Protected.SequenceEqual(ProtectedProperties(target.Leader)),
                                "MLeader changed during preflight: " + target.Change.Handle);
                        }
                        foreach (var target in targets.Where(target => target.WouldChange))
                        {
                            target.Plan.Apply(target.Leader);
                            target.TextPlan?.Invoke(target.Leader);
                            target.Readback = Describe(target.Leader);
                        }
                    }

                    var results = targets.Select(target => ReadResult(target, apply)).ToArray();
                    CheckDrawing(doc, input);
                    if (apply)
                    {
                        commitStarted = true;
                        tx.Commit();
                    }
                    return CommandResult.Success(new
                    {
                        document_path = input.ExpectedDocument,
                        fingerprint = input.ExpectedFingerprint,
                        dry_run = input.DryRun,
                        committed = apply,
                        atomic = true,
                        saved = false,
                        count = results.Length,
                        results
                    });
                }
            }
            catch (Exception ex)
            {
                return CommandResult.Fail("leader formatting failed: " + ErrorSanitizer.Sanitize(ex.Message) +
                    (commitStarted ? "; commit outcome uncertain; inspect the drawing before retrying" : ""));
            }
        }

        private static object ReadResult(Target target, bool apply)
        {
            var actual = Describe(target.Leader);
            var projected = apply ? target.Plan.After : target.Plan.Before;
            var readback = target.Readback ?? target.Plan.Before;
            Require(actual != null && SameGeometry(projected, actual) && readback.Matches(actual) &&
                target.Protected.SequenceEqual(ProtectedProperties(target.Leader)),
                "MLeader arrow, geometry, styling or readback mismatch: " + target.Change.Handle);
            return new
            {
                handle = target.Change.Handle,
                before = target.Plan.Before,
                planned_format = target.Plan.After,
                text_format = target.Change.TextFormat,
                after = actual,
                would_change = target.WouldChange,
                changed = !target.Plan.Before.Matches(actual)
            };
        }

        private static void CheckDrawing(Document doc, LeaderFormatRequest input)
        {
            var error = DocumentGuard.Validate(doc, input.ExpectedDocument, input.ExpectedFingerprint);
            Require(error == null, error);
            Require(doc.Editor.IsQuiescent, "finish the active AutoCAD command before formatting a leader");
        }

        private static object[] ProtectedProperties(MLeader leader)
        {
            var properties = new List<object>
            {
                leader.ObjectId, leader.OwnerId, leader.LayerId, leader.MLeaderStyle, leader.ContentType,
                leader.Color.ColorMethod, leader.Color.ColorValue, leader.LinetypeId, leader.LinetypeScale,
                leader.Transparency, leader.LineWeight, leader.Visible, leader.PlotStyleNameId, leader.MaterialId,
                leader.LeaderLineType, leader.LeaderLineTypeId, leader.LeaderLineWeight,
                leader.LeaderLineColor.ColorMethod, leader.LeaderLineColor.ColorValue, leader.ArrowSize,
                leader.ArrowSymbolId, leader.Scale, leader.LandingGap, leader.EnableFrameText,
                leader.EnableAnnotationScale, leader.ExtendLeaderToText
            };
            foreach (int cluster in leader.GetLeaderIndexes().Cast<int>().OrderBy(index => index))
            {
                properties.Add(cluster);
                foreach (int line in leader.GetLeaderLineIndexes(cluster).Cast<int>().OrderBy(index => index))
                {
                    var color = leader.GetLeaderLineColor(line);
                    properties.AddRange(new object[]
                    {
                        line, leader.VerticesCount(line), leader.GetArrowSymbolId(line),
                        leader.GetLeaderLineType(line), leader.GetLeaderLineTypeId(line),
                        leader.GetLeaderLineWeight(line), color.ColorMethod, color.ColorValue
                    });
                }
            }
            return properties.ToArray();
        }

        private sealed class Target
        {
            internal Target(LeaderFormatChange change, MLeader leader, Plan plan, Action<MLeader> textPlan, object[] properties)
            {
                Change = change;
                Leader = leader;
                Plan = plan;
                TextPlan = textPlan;
                Protected = properties;
            }

            internal LeaderFormatChange Change { get; }
            internal MLeader Leader { get; }
            internal Plan Plan { get; }
            internal Action<MLeader> TextPlan { get; }
            internal object[] Protected { get; }
            internal bool WouldChange => Plan.WouldChange || TextPlan != null;
            internal LeaderFormatSnapshot Readback { get; set; }
        }
    }
}
