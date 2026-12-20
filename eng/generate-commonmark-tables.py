"""Run with the WHATWG entities.json and Unicode 15.1 CaseFolding.txt listed in THIRD-PARTY-NOTICES.md."""

from itertools import groupby
import json
from pathlib import Path
import sys


def utf16(text):
    data = text.encode("utf-16-le")
    return [data[i] | data[i + 1] << 8 for i in range(0, len(data), 2)]


def escaped(units):
    return "".join(f"\\u{value:04X}" for value in units)


def chunks(items, width):
    for index in range(0, len(items), width):
        yield items[index:index + width]


def write_table(name, table):
    file = Path(__file__).resolve().parents[1] / "src" / "Syntamark" / f"CommonMark{name}.cs"
    marker = "    private static class Table\n"
    prefix, _ = file.read_text(encoding="utf8").split(marker)
    content = prefix + marker + "    {\n" + table + "\n    }\n}\n"
    file.write_bytes(content.encode("utf8"))


def entities(data):
    entries = [(name[1:-1], value["characters"]) for name, value in data.items() if name.endswith(";")]
    if len(entries) != 2125 or any(not name.isascii() or not name.isalnum() for name, _ in entries):
        raise ValueError("Expected 2,125 semicolon-terminated WHATWG names.")
    entries.sort(key=lambda entry: (len(entry[0]), entry[0]))
    names = "".join(name for name, _ in entries)
    groups = []
    start = offset = 0
    for size, group in groupby(entries, key=lambda entry: len(entry[0])):
        count = sum(1 for _ in group)
        groups.append(f"            {size} => ({offset}, {start}, {start + count}),")
        start += count
        offset += size * count
    values = [f'            {i} => "{escaped(utf16(value))}",' for i, (_, value) in enumerate(entries)]
    names_text = " +\n".join(f'            "{s}"' for s in chunks(names, 100))
    names_utf8 = " +\n".join(f'            "{s}"u8' for s in chunks(names, 100))
    return f"""#if NETSTANDARD2_0
        internal const string Names =
{names_text};
#else
        internal static ReadOnlySpan<byte> Names =>
{names_utf8};
#endif

        internal static (int Offset, int First, int End) Group(int length) => length switch
        {{
{chr(10).join(groups)}
            _ => default,
        }};

        internal static string Value(int index) => index switch
        {{
{chr(10).join(values)}
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        }};"""


def folding(data):
    entries = {}
    for line in data.splitlines():
        fields = line.partition("#")[0].split(";")
        if len(fields) >= 3 and fields[1].strip() in ("C", "F"):
            entries[int(fields[0], 16)] = "".join(chr(int(cp, 16)) for cp in fields[2].split())
    if len(entries) != 1530:
        raise ValueError("Expected 1,530 full/common case-folding mappings.")
    supplementary = sum(cp < 0x10000 for cp in entries)
    units = []
    for cp, value in sorted(entries.items()):
        mapping = utf16(value)
        if cp >= 0x20000 or not 1 <= len(mapping) <= 3 or 0 in mapping:
            raise ValueError(f"Mapping U+{cp:04X} is outside the four-word row format.")
        units.extend([cp & 0xffff] + mapping + [0] * (3 - len(mapping)))
    data_text = " +\n".join(f'            "{escaped(row)}"' for row in chunks(units, 16))
    data_words = "\n".join("            " + ", ".join(f"0x{w:04X}" for w in row) + "," for row in chunks(units, 12))
    return f"""        internal const int SupplementaryStart = {supplementary};
#if NETSTANDARD2_0
        internal const string Rows =
{data_text};
#else
        internal static ReadOnlySpan<ushort> Rows =>
        [
{data_words}
        ];
#endif"""


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit("Usage: python eng/generate-commonmark-tables.py entities.json CaseFolding.txt")
    names = entities(json.loads(Path(sys.argv[1]).read_bytes()))
    mappings = folding(Path(sys.argv[2]).read_text(encoding="utf8"))
    write_table("Entities", names)
    write_table("CaseFolding", mappings)
