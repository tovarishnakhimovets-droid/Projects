using System;
using Autodesk.AutoCAD.ApplicationServices;
using Bimwright.Dwg.Plugin.Tables;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Handlers
{
    public sealed class ReadTableHandler : IAcadCommand
    {
        public string Name => "read_table";
        public string Description => "Read native table cells and their metadata within an optional bounded range.";
        public CommandSchema Schema => CommandSchemas.ReadTable;

        public CommandResult Execute(Document doc, JToken parameters)
        {
            if (!TableReadInput.TryParse(parameters, out var input, out var error)) return CommandResult.Fail(error);
            try { return CommandResult.Success(TableService.Read(doc, input)); }
            catch (Exception ex) { return CommandResult.Fail("table reading failed: " + ErrorSanitizer.Sanitize(ex.Message)); }
        }
    }

    public sealed class WriteTableCellsHandler : IAcadCommand
    {
        public string Name => "write_table_cells";
        public string Description => "Replace explicit native table cell texts in one guarded transaction.";
        public CommandSchema Schema => CommandSchemas.WriteTableCells;

        public CommandResult Execute(Document doc, JToken parameters)
        {
            if (!TableWriteInput.TryParse(parameters, out var input, out var error)) return CommandResult.Fail(error);
            try { return CommandResult.Success(TableService.Write(doc, input)); }
            catch (Exception ex) { return CommandResult.Fail("table write failed: " + ErrorSanitizer.Sanitize(ex.Message)); }
        }
    }
}
