"""Explicit live Excel→DWG smoke test in a pre-created, named scratch drawing.

Run with the bridge development environment. The insert phase creates and closes
its own unsaved Excel workbook. After real Ctrl+Z/Ctrl+Y in AutoCAD, use the
undone/redone phase to verify the recorded handle through read-only MCP calls.
The script never opens, saves or closes a DWG and refuses another drawing path.
"""

import argparse
from contextlib import AsyncExitStack
import json
from pathlib import Path

import anyio
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


async def connect(stack, parameters):
    rx, tx = await stack.enter_async_context(stdio_client(parameters))
    session = await stack.enter_async_context(ClientSession(rx, tx))
    await session.initialize()
    return session


async def call(session, name, arguments, allow_error=False):
    response = await session.call_tool(name, arguments)
    texts = [block.text for block in response.content if block.type == "text"]
    result = json.loads(texts[0]) if texts else {}
    if not allow_error and (response.isError or result.get("ok") is False):
        raise RuntimeError(f"{name}: {result}")
    if result.get("ok") is False:
        return result
    return result.get("result", result)


async def main(options):
    async with AsyncExitStack() as stack:
        server = Path(options.server)
        command = str(server) if server.suffix.lower() == ".exe" else "dotnet"
        arguments = [] if server.suffix.lower() == ".exe" else [str(server)]
        dwg = await connect(stack, StdioServerParameters(
            command=command, args=arguments + ["--target", str(options.year), "--toolsets", "query,modify,drawing,view"],
            env={"BIMWRIGHT_DWG_READ_ONLY": "false", "BIMWRIGHT_DWG_ENABLE_TOOLBAKER": "false",
                 "Logging__LogLevel__Default": "Warning"}))
        info = await call(dwg, "dwg_get_drawing_info", {})
        if str(info.get("document_path", "")).casefold() != str(options.drawing.resolve()).casefold():
            raise RuntimeError("The active drawing is not the explicitly requested scratch DWG")
        identity = {"expected_document": info["document_path"], "expected_fingerprint": info["fingerprint"]}
        if options.phase != "insert":
            report = json.loads(options.report.read_text(encoding="utf-8"))
            if report["identity"] != identity:
                raise RuntimeError("Scratch drawing identity changed")
            properties = await call(dwg, "dwg_get_entity_properties", {
                "handles": json.dumps([report["insertion"]["handle"]]), "includeGeometry": True})
            report[options.phase] = properties
            options.report.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
            rows = properties["entities"]
            assert len(rows) == 1 and rows[0]["handle"] == report["insertion"]["handle"], properties
            if options.phase == "undone":
                assert rows[0]["ok"] is False and rows[0]["entity"] is None, properties
            else:
                assert rows[0]["ok"] is True, properties
                entity = rows[0]["entity"]
                assert entity["type"] == "Ole2Frame" and entity["layer"] == report["insertion"]["layer"], entity
                for corner in ("min", "max"):
                    for axis in ("x", "y", "z"):
                        assert abs(entity["extents"][corner][axis] - report["insertion"]["bounds"][corner][axis]) < 1e-5, entity
            print(json.dumps({"PASS": options.phase, "properties": properties}, ensure_ascii=False))
            return

        office_root = options.office.resolve()
        office = await connect(stack, StdioServerParameters(
            command=str(office_root / ".venv/Scripts/python.exe"),
            args=["-B", "-X", "utf8", str(office_root / "server.py")], cwd=str(office_root)))
        source = await call(office, "office_create", {"application": "excel", "visible": False})
        workbook_id = source["workbook_id"]
        source_arguments = {"workbook_id": workbook_id, "worksheet": "Лист1", "address": "A1:C5"}
        try:
            sheets = await call(office, "excel_sheets", {"workbook_id": workbook_id})
            # Use Excel's returned sheet name so the check works in any UI language.
            sheet_rows = sheets.get("worksheets", sheets.get("sheets", []))
            source_arguments["worksheet"] = sheet_rows[0]["name"]
            before = await call(office, "excel_read_range", source_arguments)
            values = [["Сеть", "Длина, м", "Примечание"], ["НВ", 123.5, "Открытая"],
                      ["НК1", 45.25, "Футляр"], ["НК2", 67.75, "Закрытая"], ["Итого", 236.5, "v4 OLE"]]
            await call(office, "excel_write_range", dict(source_arguments, expected_values=before["values"], values=values))
            await call(office, "excel_format_range", dict(source_arguments, font_size=10, autofit="columns"))
            await call(office, "excel_format_range", dict(source_arguments, address="A1:C1", bold=True, fill_color="#D9EAF7"))
            settings_before = await call(dwg, "dwg_get_settings", {"ids": ["system.display_ole_scale"]})
            copied = await call(office, "excel_copy_range", source_arguments)
            request = dict(identity, **{key: copied[key] for key in ("clipboard_sequence", "clipboard_owner", "excel_pid")},
                           insertion_point=[10.0, 20.0, 0.0], max_width=150.0, max_height=80.0)
            stale = await call(dwg, "dwg_insert_excel_ole", dict(request, clipboard_sequence=request["clipboard_sequence"] % 4294967295 + 1,
                                                              dry_run=False), allow_error=True)
            if stale.get("ok") is not False:
                raise RuntimeError(f"Stale clipboard was accepted: {stale}")
            dry_run = await call(dwg, "dwg_insert_excel_ole", dict(request, dry_run=True))
            job = await call(dwg, "dwg_insert_excel_ole", dict(request, dry_run=False))
            with anyio.fail_after(60):
                while job["state"] in ("queued", "running"):
                    await anyio.sleep(0.25)
                    job = await call(dwg, "dwg_get_excel_ole_status", {"job_id": job["job_id"]})
            settings_after = await call(dwg, "dwg_get_settings", {"ids": ["system.display_ole_scale"]})
            report = {"identity": identity, "copied": copied, "dry_run": dry_run,
                      "stale_refusal": stale, "job": job, "insertion": job.get("insertion"),
                      "settings_before": settings_before, "settings_after": settings_after}
            options.report.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
            if job["state"] != "completed" or job["settings_restored"] is not True or settings_before != settings_after:
                raise RuntimeError(f"Native result requires inspection: {job}")
            inserted = job["insertion"]
            assert inserted["embedded"] and not inserted["linked"]
            assert 0 < inserted["width"] <= 150.00001 and 0 < inserted["height"] <= 80.00001
            for axis, coordinate in zip(("x", "y", "z"), request["insertion_point"]):
                assert abs(inserted["bounds"]["min"][axis] - coordinate) < 1e-5
            print(json.dumps({"PASS": "automatic Excel OLE + fitting + preference restore + stale clipboard refusal",
                              "handle": inserted["handle"], "width": inserted["width"], "height": inserted["height"]}, ensure_ascii=False))
        finally:
            await call(office, "office_close", {"application": "excel", "target_id": workbook_id, "discard_changes": True})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--server", required=True, help="Built DWG server DLL or packaged EXE")
    parser.add_argument("--drawing", type=Path, required=True, help="Exact pre-created scratch DWG path")
    parser.add_argument("--office", type=Path, default=Path("D:/Office-Automation/MCP"), help="Existing Office MCP source root")
    parser.add_argument("--year", type=int, choices=(2026, 2027), default=2027)
    parser.add_argument("--report", type=Path, required=True, help="Report in an ignored test output directory")
    parser.add_argument("--phase", choices=("insert", "undone", "redone"), default="insert")
    anyio.run(main, parser.parse_args())
