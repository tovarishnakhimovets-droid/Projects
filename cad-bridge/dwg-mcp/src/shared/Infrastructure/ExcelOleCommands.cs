using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Bimwright.Dwg.Plugin.Drawing;
using Bimwright.Dwg.Plugin.Preferences;
using Bimwright.Dwg.Plugin.Tables;
using Newtonsoft.Json.Linq;

[assembly: CommandClass(typeof(Bimwright.Dwg.Plugin.ExcelOleCommands))]

namespace Bimwright.Dwg.Plugin
{
    public sealed class ExcelOleCommands
    {
        private const string PasteCommand = "_.PASTECLIP";
        private const string BridgeCommand = "BIMWRIGHT_MCP_PASTE_EXCEL";
        private const int MaxAppendedEntities = 256;
        private const int MaxHistory = 16;
        private static readonly TimeSpan QueueTimeout = TimeSpan.FromSeconds(45);
        private static readonly object Gate = new object();
        private static readonly Queue<Job> History = new Queue<Job>();
        private static Job current;

        private sealed class Job
        {
            internal string Id;
            internal Document Document;
            internal string Path;
            internal string Fingerprint;
            internal ObjectId Space;
            internal ObjectId SourceLayer;
            internal ObjectId TargetLayer;
            internal string LayerName;
            internal ClipboardTicket Clipboard;
            internal Point3d Point;
            internal double MaxWidth;
            internal double MaxHeight;
            internal DateTime Expires;
            internal string State = "queued";
            internal string Error;
            internal bool NativeStarted;
            internal bool? SettingsRestored;
            internal string SettingsRestoreError;
            internal object Receipt;
        }

        internal static bool IsBusy
        {
            get { lock (Gate) { ExpireQueued(); return current != null; } }
        }

        internal static CommandResult Prepare(Document doc, ExcelOleInput input)
        {
            Job job = null;
            try
            {
                job = new Job
                {
                    Path = input.ExpectedDocument, Fingerprint = input.ExpectedFingerprint,
                    Clipboard = new ClipboardTicket { Sequence = input.ClipboardSequence, ProcessId = (uint)input.ExcelPid,
                        Owner = new IntPtr(input.ClipboardOwner) },
                    Point = new Point3d(input.InsertionPoint[0], input.InsertionPoint[1], input.InsertionPoint[2]),
                    MaxWidth = input.MaxWidth, MaxHeight = input.MaxHeight, LayerName = input.Layer
                };
                var error = ValidateDrawing(doc, job.Path, job.Fingerprint, true);
                if (error != null) return CommandResult.Fail(error);
                if (IsBusy || LispJobStore.Session.IsBusy)
                    return CommandResult.Fail("finish or cancel the current Excel OLE/LISP job first");
                var db = doc.Database;
                job.Space = db.CurrentSpaceId;
                job.SourceLayer = db.Clayer;
                job.TargetLayer = ResolveLayer(db, job.LayerName);
                ValidateLayers(db, job);
                if (!TryGetClipboard(out var clipboard) || !clipboard.SameAs(job.Clipboard))
                    return CommandResult.Fail("Excel clipboard ticket changed or has no embeddable OLE data; copy the exact range again through Office");
                // Read the supported preference during preflight, without changing it.
                var settings = new AutoCadSettings();
                settings.Read(AutoCadSettingsCatalog.Find("system.display_ole_scale"));
                if (input.DryRun)
                    return CommandResult.Success(new
                    {
                        state = "ready", dry_run = true, saved = false,
                        document_path = job.Path, fingerprint = job.Fingerprint,
                        insertion_point = PointJson(job.Point), max_width = job.MaxWidth, max_height = job.MaxHeight,
                        layer = job.LayerName ?? "current", clipboard_format = "Excel OLE"
                    });
                job.Id = Guid.NewGuid().ToString("N");
                job.Document = doc;
                job.Expires = DateTime.UtcNow + QueueTimeout;
                lock (Gate)
                {
                    ExpireQueued();
                    if (current != null) return CommandResult.Fail("an Excel OLE job is already active");
                    current = job;
                    History.Enqueue(job);
                    if (History.Count > MaxHistory) History.Dequeue();
                }
                // The only command input is a fixed command and an internal nonce.
                // Its point comes from typed CAD data, never from command text.
                doc.SendStringToExecute(BridgeCommand + " " + job.Id + "\n", false, false, false);
                return Status(job.Id);
            }
            catch (System.Exception ex)
            {
                if (job?.Id != null) Finish(job, "failed", "could not queue the native Excel OLE paste");
                PluginLog.Error("Excel OLE preparation", ex);
                return CommandResult.Fail("could not prepare Excel OLE insertion: " + ex.Message);
            }
        }

        internal static CommandResult Status(string id)
        {
            if (!Guid.TryParseExact(id, "N", out _)) return CommandResult.Fail("job_id must be a 32-character hexadecimal job ID");
            lock (Gate)
            {
                ExpireQueued();
                foreach (var job in History)
                    if (string.Equals(job.Id, id, StringComparison.OrdinalIgnoreCase))
                        return CommandResult.Success(new
                        {
                            job_id = job.Id, state = job.State,
                            document_path = job.Path, fingerprint = job.Fingerprint,
                            dry_run = false, saved = false, execution_started = job.NativeStarted,
                            completion_confirmed = job.State == "completed",
                            may_have_partial_changes = job.State == "uncertain",
                            retry_forbidden = job.State == "running" || job.State == "queued" || job.State == "uncertain",
                            settings_restored = job.SettingsRestored, settings_restore_error = job.SettingsRestoreError,
                            error = job.Error, insertion = job.Receipt
                        });
                return CommandResult.Fail("unknown Excel OLE job; verify the drawing before attempting another insertion");
            }
        }

        internal static void Shutdown()
        {
            lock (Gate)
            {
                if (current?.State == "queued") End(current, "cancelled", "Excel OLE job revoked before native execution", null);
            }
        }

        [CommandMethod(BridgeCommand, CommandFlags.Modal | CommandFlags.NoHistory)]
        public static void PasteExcel()
        {
            var manager = Application.DocumentManager;
            var doc = manager.MdiActiveDocument;
            if (doc == null) return;
            Job job = null;
            Database db = null;
            AutoCadSettings settings = null;
            string profile = null;
            JToken originalScaleDialog = null;
            bool preferenceTouched = false;
            string state = "failed", error = null;
            object receipt = null;
            var appended = new HashSet<ObjectId>();
            bool overflow = false, watchingDatabase = false, watchingDocument = false, documentClosing = false;
            ObjectEventHandler onAppend = (sender, args) =>
            {
                if (!(args.DBObject is Entity entity)) return;
                if (appended.Count >= MaxAppendedEntities) { overflow = true; return; }
                if (!entity.ObjectId.IsNull) appended.Add(entity.ObjectId);
            };
            DocumentCollectionEventHandler onClosing = null;
            void StopWatching()
            {
                if (watchingDatabase)
                {
                    watchingDatabase = false;
                    try { db.ObjectAppended -= onAppend; }
                    catch (System.Exception ex) { PluginLog.Error("Excel OLE database observer cleanup", ex); }
                }
                if (watchingDocument)
                {
                    watchingDocument = false;
                    try { manager.DocumentToBeDestroyed -= onClosing; }
                    catch (System.Exception ex) { PluginLog.Error("Excel OLE document observer cleanup", ex); }
                }
            }
            onClosing = (sender, args) =>
            {
                if (!ReferenceEquals(args.Document, doc)) return;
                documentClosing = true;
                StopWatching();
            };
            try
            {
                // Consume the pre-supplied nonce even after revocation or expiry.
                var nonce = doc.Editor.GetString(new PromptStringOptions("\nExcel OLE job: ") { AllowSpaces = false });
                if (nonce.Status != PromptStatus.OK) return;
                lock (Gate)
                {
                    ExpireQueued();
                    if (current?.State != "queued" || !ReferenceEquals(current.Document, doc) ||
                        !string.Equals(nonce.StringResult, current.Id, StringComparison.Ordinal)) return;
                    job = current;
                    job.State = "running";
                }
                error = ValidateDrawing(doc, job.Path, job.Fingerprint, false);
                if (error != null) return;
                db = doc.Database;
                if (db.CurrentSpaceId != job.Space) { error = "drawing space changed before Excel OLE execution"; return; }
                ValidateLayers(db, job);
                if (LispJobStore.Session.IsBusy || !TryGetClipboard(out var clipboard) || !clipboard.SameAs(job.Clipboard))
                { error = "clipboard or CAD execution state changed before Excel OLE execution"; return; }
                settings = new AutoCadSettings();
                profile = settings.Profile;
                var definition = AutoCadSettingsCatalog.Find("system.display_ole_scale");
                originalScaleDialog = settings.Read(definition);
                preferenceTouched = true;
                settings.Write(definition, new JValue(false));
                if (settings.Read(definition).Value<bool>())
                { error = "AutoCAD did not disable the OLE sizing dialog"; return; }
                manager.DocumentToBeDestroyed += onClosing;
                watchingDocument = true;
                db.ObjectAppended += onAppend;
                watchingDatabase = true;
                error = ValidateDrawing(doc, job.Path, job.Fingerprint, false);
                if (error != null) return;
                ValidateLayers(db, job);
                if (db.CurrentSpaceId != job.Space || settings.Profile != profile ||
                    !TryGetClipboard(out var finalClip) || !finalClip.SameAs(job.Clipboard))
                { error = "document, space, profile or clipboard changed immediately before Excel OLE execution"; return; }
                lock (Gate)
                {
                    if (!ReferenceEquals(current, job) || job.State != "running") return;
                    job.NativeStarted = true;
                }
                // Command input uses the current UCS. The requested point is WCS.
                var commandPoint = job.Point.TransformBy(doc.Editor.CurrentUserCoordinateSystem.Inverse());
                doc.Editor.Command(PasteCommand, commandPoint);
                state = "uncertain";
                if (documentClosing || !ReferenceEquals(manager.MdiActiveDocument, doc) || db.CurrentSpaceId != job.Space)
                { error = "drawing closed or changed before Excel OLE readback"; return; }
                if (IsPasteActive())
                { error = "PASTECLIP did not finish; inspect AutoCAD and the drawing before retrying"; return; }
                receipt = FitInsertion(db, job, appended, overflow);
                state = "completed";
                error = null;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex) when (job != null && ex.ErrorStatus == ErrorStatus.UserBreak &&
                (!job.NativeStarted || appended.Count == 0 && !overflow))
            {
                state = "cancelled";
                error = "native Excel OLE insertion was cancelled";
            }
            catch (System.Exception ex)
            {
                PluginLog.Error("Excel OLE paste", ex);
                state = job?.NativeStarted == true ? "uncertain" : "failed";
                error = ex.Message;
            }
            finally
            {
                StopWatching();
                if (job != null)
                {
                    if (preferenceTouched)
                        RestorePreference(settings, profile, originalScaleDialog, job);
                    Finish(job, state, error, receipt);
                }
            }
        }

        private static ObjectId ResolveLayer(Database db, string name)
        {
            if (name == null) return db.Clayer;
            using (var tx = db.TransactionManager.StartOpenCloseTransaction())
            {
                var layers = (LayerTable)tx.GetObject(db.LayerTableId, OpenMode.ForRead);
                if (!layers.Has(name)) throw new ArgumentException("target layer does not exist");
                return layers[name];
            }
        }

        private static void ValidateLayers(Database db, Job job)
        {
            if (db.Clayer != job.SourceLayer) throw new InvalidOperationException("current layer changed before Excel OLE insertion");
            using (var tx = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in new[] { job.SourceLayer, job.TargetLayer })
                {
                    if (id.IsNull || !id.IsValid || id.IsErased) throw new InvalidOperationException("insertion layer no longer exists");
                    var layer = (LayerTableRecord)tx.GetObject(id, OpenMode.ForRead);
                    if (layer.IsLocked || layer.IsFrozen || layer.IsDependent)
                        throw new InvalidOperationException("insertion layers must be unlocked, thawed and local");
                    if (id == job.TargetLayer && job.LayerName != null && !string.Equals(layer.Name, job.LayerName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("target layer changed before Excel OLE insertion");
                }
            }
        }

        private static string ValidateDrawing(Document doc, string path, string fingerprint, bool requireIdle)
        {
            if (doc == null) return "an active saved DWG is required";
            var error = DocumentGuard.Validate(doc, path, fingerprint);
            if (error != null) return error;
            if (doc.IsReadOnly) return "the active DWG is read-only";
            if (requireIdle && !doc.Editor.IsQuiescent) return "finish the active AutoCAD command before Excel OLE insertion";
            return null;
        }

        private static object FitInsertion(Database db, Job job, HashSet<ObjectId> appended, bool overflow)
        {
            if (overflow) throw new InvalidOperationException("native paste appended too many entities to verify");
            using (var tx = db.TransactionManager.StartTransaction())
            {
                Ole2Frame frame = null;
                foreach (var id in appended)
                {
                    if (id.IsNull || !id.IsValid || id.IsErased || id.IsEffectivelyErased) continue;
                    if (frame != null || !(tx.GetObject(id, OpenMode.ForRead) is Ole2Frame candidate))
                        throw new InvalidOperationException("native paste did not create exactly one Excel OLE entity");
                    frame = candidate;
                }
                if (frame == null || frame.OwnerId != job.Space || frame.Type != Ole2Frame.ItemType.Embedded ||
                    frame.IsLinked || (frame.UserType ?? "").IndexOf("Excel", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidOperationException("native paste did not create a verified embedded Excel OLE");
                var before = frame.GeometricExtents;
                var width = before.MaxPoint.X - before.MinPoint.X;
                var height = before.MaxPoint.Y - before.MinPoint.Y;
                var scale = Math.Min(job.MaxWidth / width, job.MaxHeight / height);
                if (width <= 0 || height <= 0 || scale <= 0 || double.IsInfinity(scale) || double.IsNaN(scale))
                    throw new InvalidOperationException("Excel OLE has invalid display bounds");
                frame.UpgradeOpen();
                frame.LockAspect = true;
                frame.WcsWidth *= scale;
                frame.LayerId = job.TargetLayer;
                var fitted = frame.GeometricExtents;
                frame.TransformBy(Matrix3d.Displacement(job.Point - fitted.MinPoint));
                var bounds = frame.GeometricExtents;
                var expectedWidth = width * scale;
                var expectedHeight = height * scale;
                width = bounds.MaxPoint.X - bounds.MinPoint.X;
                height = bounds.MaxPoint.Y - bounds.MinPoint.Y;
                var widthTolerance = Math.Max(1e-6, expectedWidth * 1e-8);
                var heightTolerance = Math.Max(1e-6, expectedHeight * 1e-8);
                if (!(width > 0 && height > 0 && width <= job.MaxWidth + widthTolerance && height <= job.MaxHeight + heightTolerance) ||
                    Math.Abs(width - expectedWidth) > widthTolerance || Math.Abs(height - expectedHeight) > heightTolerance ||
                    bounds.MinPoint.DistanceTo(job.Point) > Math.Max(widthTolerance, heightTolerance) || frame.LayerId != job.TargetLayer)
                    throw new InvalidOperationException("Excel OLE placement did not match the requested region");
                var receipt = new
                {
                    handle = frame.Handle.ToString(), entity_type = "Ole2Frame", user_type = frame.UserType,
                    embedded = true, linked = false, layer = frame.Layer,
                    insertion_point = PointJson(job.Point), location = PointJson(frame.Location),
                    width, height, ole_width = frame.WcsWidth, ole_height = frame.WcsHeight,
                    max_width = job.MaxWidth, max_height = job.MaxHeight, scale,
                    bounds = new { min = PointJson(bounds.MinPoint), max = PointJson(bounds.MaxPoint) }
                };
                tx.Commit();
                return receipt;
            }
        }

        private static object PointJson(Point3d point) => new { x = point.X, y = point.Y, z = point.Z };

        private static void RestorePreference(AutoCadSettings settings, string profile, JToken original, Job job)
        {
            try
            {
                if (settings.Profile != profile) throw new InvalidOperationException("AutoCAD profile changed before preference restoration");
                var definition = AutoCadSettingsCatalog.Find("system.display_ole_scale");
                settings.Write(definition, original);
                if (!JToken.DeepEquals(settings.Read(definition), original))
                    throw new InvalidOperationException("OLE sizing-dialog preference restoration failed readback");
                lock (Gate) job.SettingsRestored = true;
            }
            catch (System.Exception ex)
            {
                PluginLog.Error("Excel OLE preference restoration", ex);
                lock (Gate) { job.SettingsRestored = false; job.SettingsRestoreError = ex.Message; }
            }
        }

        private static bool IsPasteActive()
        {
            var names = Application.GetSystemVariable("CMDNAMES") as string;
            return names?.IndexOf("PASTECLIP", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void ExpireQueued()
        {
            if (current?.State == "queued" && DateTime.UtcNow > current.Expires)
                End(current, "failed", "Excel OLE command did not start before its queue deadline", null);
        }

        private static void Finish(Job job, string state, string error, object receipt = null)
        {
            lock (Gate)
            {
                if (ReferenceEquals(current, job)) End(job, state, error, receipt);
            }
        }

        private static void End(Job job, string state, string error, object receipt)
        {
            job.State = state;
            job.Error = error;
            job.Receipt = receipt;
            job.Document = null;
            current = null;
        }

        private struct ClipboardTicket
        {
            internal uint Sequence;
            internal uint ProcessId;
            internal IntPtr Owner;
            internal bool SameAs(ClipboardTicket other) =>
                Sequence == other.Sequence && ProcessId == other.ProcessId && Owner == other.Owner;
        }

        private static bool TryGetClipboard(out ClipboardTicket ticket)
        {
            ticket = default(ClipboardTicket);
            var sequence = GetClipboardSequenceNumber();
            var owner = GetClipboardOwner();
            if (sequence == 0 || owner == IntPtr.Zero || GetWindowThreadProcessId(owner, out var pid) == 0 || pid == 0)
                return false;
            try
            {
                using (var process = Process.GetProcessById(checked((int)pid)))
                    if (!string.Equals(process.ProcessName, "EXCEL", StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            var embedSource = RegisterClipboardFormat("Embed Source");
            var embeddedObject = RegisterClipboardFormat("Embedded Object");
            if (!(embedSource != 0 && IsClipboardFormatAvailable(embedSource)) &&
                !(embeddedObject != 0 && IsClipboardFormatAvailable(embeddedObject))) return false;
            if (GetClipboardOwner() != owner || GetClipboardSequenceNumber() != sequence) return false;
            ticket = new ClipboardTicket { Sequence = sequence, Owner = owner, ProcessId = pid };
            return true;
        }

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")]
        private static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsClipboardFormatAvailable(uint format);
    }
}
