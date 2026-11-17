using Autodesk.AutoCAD.ApplicationServices;
using Bimwright.Dwg.Plugin.Tables;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Handlers
{
    public sealed class InsertExcelOleHandler : IAcadCommand
    {
        public string Name => "insert_excel_ole";
        public string Description => "Paste the range already copied in desktop Excel as one embedded OLE object.";
        public CommandSchema Schema => CommandSchemas.InsertExcelOle;

        public CommandResult Execute(Document doc, JToken parameters)
        {
            var validation = SchemaValidator.Validate(Name, parameters, Schema);
            if (!validation.Ok) return CommandResult.Fail(validation.Error);
            if (!ExcelOleInput.TryParse(parameters, out var input, out var error)) return CommandResult.Fail(error);
            return ExcelOleCommands.Prepare(doc, input);
        }
    }

    public sealed class GetExcelOleStatusHandler : IAcadCommand
    {
        public string Name => "get_excel_ole_status";
        public string Description => "Read a queued Excel OLE paste job without waiting for placement input.";
        public CommandSchema Schema => CommandSchemas.GetExcelOleStatus;

        public CommandResult Execute(Document doc, JToken parameters)
        {
            var validation = SchemaValidator.Validate(Name, parameters, Schema);
            if (!validation.Ok) return CommandResult.Fail(validation.Error);
            if (((JObject)parameters).Count != 1) return CommandResult.Fail($"{Name} only accepts 'job_id'");
            return ExcelOleCommands.Status(parameters.Value<string>("job_id"));
        }
    }
}
