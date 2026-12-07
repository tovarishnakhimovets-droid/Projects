using System;
using Autodesk.AutoCAD.ApplicationServices;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Documents
{
    internal sealed class CopyBetweenDocumentsCommand : IAcadCommand
    {
        public string Name => "copy_between_documents";
        public string Description => "Copy editable entities between two explicitly identified open drawings.";
        public CommandSchema Schema => CommandSchemas.CopyBetweenDocuments;

        public CommandResult Execute(Document document, JToken parameters)
        {
            if (!CopyBetweenDocumentsInput.TryParse(parameters, out var input, out var error))
                return CommandResult.Fail(error);

            return DocumentInvoker.InvokeApplication(() =>
            {
                var source = DocumentRouting.Resolve(input.SourceDocumentId);
                var target = DocumentRouting.Resolve(input.TargetDocumentId);
                if (ReferenceEquals(source, target) || source.Database == target.Database)
                    return CommandResult.Fail("source and target must be separate open drawings");

                ValidateIdentityAndTarget(source, target, input);
                using (source.LockDocument(DocumentLockMode.Read, null, null, false))
                using (input.DryRun
                    ? target.LockDocument(DocumentLockMode.Read, null, null, false)
                    : target.LockDocument(DocumentLockMode.Write, null, null, false))
                {
                    ValidateIdentityAndTarget(source, target, input);
                    return CommandResult.Success(CopyBetweenDocumentsService.Execute(source, target, input));
                }
            });
        }

        private static void ValidateIdentityAndTarget(Document source, Document target, CopyBetweenDocumentsInput input)
        {
            if (!Guid.TryParse(source.Database.FingerprintGuid, out var sourceFingerprint) ||
                sourceFingerprint != input.SourceFingerprint)
                throw new InvalidOperationException("source drawing fingerprint changed; list open drawings again");
            if (!Guid.TryParse(target.Database.FingerprintGuid, out var targetFingerprint) ||
                targetFingerprint != input.TargetFingerprint)
                throw new InvalidOperationException("target drawing fingerprint changed; list open drawings again");
            if (input.DryRun) return;
            if (!ReferenceEquals(Application.DocumentManager.MdiActiveDocument, target))
                throw new InvalidOperationException("activate the target drawing before applying so the copy has one Undo step");
            if (target.IsReadOnly)
                throw new InvalidOperationException("target drawing is read-only");
            if (!target.Editor.IsQuiescent)
                throw new InvalidOperationException("finish the active AutoCAD command before applying the copy");
        }
    }
}
