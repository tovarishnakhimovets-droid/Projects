"""Run native TABLE acceptance checks against an explicitly named scratch DWG.

Start AutoCAD with the candidate plugin and open a disposable copy of the 17×5
template. This check edits that copy in memory and leaves the file on disk intact.
"""

import argparse
import hashlib
import json
from pathlib import Path
import time

import anyio
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


async def call(client, name, arguments, *, expect_failure=False):
    reply = await client.call_tool(name, arguments)
    response = json.loads(next(block.text for block in reply.content if block.type == "text"))
    assert not reply.isError, response
    assert response["ok"] is not expect_failure, response
    return response["error"] if expect_failure else response["result"]


def signature(table):
    return {name: table[name] for name in (
        "rows", "columns", "row_heights", "column_widths", "merges", "cell_formats", "bounds"
    )}


def on_disk(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


async def check(client, options):
    started = time.monotonic()
    initial_file = on_disk(options.drawing)
    info = await call(client, "dwg_get_drawing_info", {})
    expected_path = options.drawing.resolve()
    assert Path(info["document_path"]).resolve() == expected_path, info
    identity = {"expected_document": info["document_path"], "expected_fingerprint": info["fingerprint"],
                "handle": options.handle}
    await client.list_tools()

    async def read(range_=None):
        arguments = dict(identity)
        if range_ is not None:
            arguments["range"] = range_
        return await call(client, "dwg_read_table", arguments)

    async def write(changes, dry_run=None, *, expect_failure=False):
        arguments = dict(identity, changes=changes)
        if dry_run is not None:
            arguments["dry_run"] = dry_run
        return await call(client, "dwg_write_table_cells", arguments, expect_failure=expect_failure)

    baseline = await read()
    assert (baseline["rows"], baseline["columns"]) == (17, 5), (baseline["rows"], baseline["columns"])
    assert any(cell["has_inline_format"] and cell["raw_text"] != cell["displayed_text"]
               for cell in baseline["cell_details"] if cell["row"] < 3), "Expected native inline formatting in the header"
    area = {"start_row": 3, "start_column": 0, "end_row": 16, "end_column": 4}
    range_before = await read(area)
    assert range_before["cells"] == baseline["cells"][3:], range_before["cells"]
    assert [(cell["row"], cell["column"]) for cell in range_before["cell_details"]] == [
        (row, column) for row in range(3, 17) for column in range(5)]
    columns = ("П", "Т", "Трубопровод ", "У", "Отметка ")
    changes = [{"row": row, "column": column, "expected_text": baseline["cells"][row][column],
                "new_text": f"{name}{row - 2:02d}"}
               for row in range(3, 17) for column, name in enumerate(columns)]
    assert len(changes) == 70
    preview = await write(changes)
    assert preview["dry_run"] is True and preview["committed"] is False, preview
    assert await read() == baseline, "Dry run changed the table"
    assert (await call(client, "dwg_get_drawing_info", {}))["dbmod"] == info["dbmod"], "Dry run changed DBMOD"

    conflict = [*changes[:-1], dict(changes[-1], expected_text="Устаревшее значение")]
    refused = await write(conflict, False, expect_failure=True)
    assert "expected_text" in refused, refused
    assert await read() == baseline, "Conflict changed the table"

    receipt = await write(changes, False)
    assert receipt["committed"] is True and receipt["saved"] is False, receipt
    written = await read()
    assert signature(written) == signature(baseline), "Write changed table geometry or styles"
    assert written["cells"][:3] == baseline["cells"][:3], "Write changed the header"
    assert [cell for cell in written["cell_details"] if cell["row"] < 3] == [
        cell for cell in baseline["cell_details"] if cell["row"] < 3], "Write changed header metadata"
    for edit in changes:
        assert written["cells"][edit["row"]][edit["column"]] == edit["new_text"], edit

    selected = (changes[0], changes[39], changes[-1])
    cleared = await write([dict(edit, expected_text=edit["new_text"], new_text="") for edit in selected], False)
    assert cleared["committed"] is True and cleared["saved"] is False, cleared
    final = await read()
    assert signature(final) == signature(baseline), "Clearing changed table geometry or styles"
    targets = {(edit["row"], edit["column"]) for edit in selected}
    for row in range(17):
        for column in range(5):
            assert final["cells"][row][column] == ("" if (row, column) in targets else written["cells"][row][column]), (row, column)
    assert on_disk(options.drawing) == initial_file, "The tool saved the scratch DWG"
    return {"drawing": str(expected_path), "handle": options.handle, "fingerprint": info["fingerprint"],
            "read_range": area, "written": len(changes), "cleared": len(selected), "dry_run_unchanged": True,
            "conflict_unchanged": True, "conflict_error": refused, "geometry_and_formats_preserved": True,
            "file_unchanged": True, "elapsed_seconds": round(time.monotonic() - started, 2)}


async def main(options):
    executable = options.server.resolve()
    arguments = ["--target", str(options.year), "--toolsets", "query,modify,drawing", "--disable-toolbaker"]
    if executable.suffix.lower() == ".dll":
        arguments.insert(0, str(executable))
        command = "dotnet"
    else:
        command = str(executable)
    parameters = StdioServerParameters(command=command, args=arguments,
                                       env={"BIMWRIGHT_DWG_READ_ONLY": "false", "Logging__LogLevel__Default": "Warning"})
    with anyio.fail_after(120):
        async with stdio_client(parameters) as (receive, send):
            async with ClientSession(receive, send) as client:
                info = await client.initialize()
                results = await check(client, options)
                results["mcp_version"] = info.serverInfo.version
    output = json.dumps(results, ensure_ascii=False, indent=2)
    if options.report:
        options.report.write_text(output + "\n", encoding="utf-8")
    print(output)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--server", required=True, type=Path, help="Built server DLL or packaged EXE")
    parser.add_argument("--drawing", required=True, type=Path, help="Exact path of the disposable 17×5 test drawing")
    parser.add_argument("--handle", required=True, help="Hex handle of the native test table")
    parser.add_argument("--year", type=int, choices=(2026, 2027), default=2027)
    parser.add_argument("--report", type=Path, help="Optional JSON report in ignored test output")
    anyio.run(main, parser.parse_args())
