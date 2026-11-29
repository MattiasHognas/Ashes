using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmImageLinker
{
    /// <summary>
    /// The link map of the executable <see cref="LinkLinuxExecutable"/> builds from
    /// <paramref name="objectBytes"/>: one line per function symbol of the object's <c>.text</c>,
    /// <c>&lt;hex address&gt; &lt;hex size&gt; &lt;name&gt;</c>, sorted by address, after a line for the
    /// process-entry trampoline. It reads the object only; the executable does not depend on it.
    /// </summary>
    public static string LinuxLinkMapText(byte[] objectBytes)
    {
        ReadOnlySpan<byte> bytes = objectBytes;
        (ElfSectionHeader[] sections, ushort sectionNamesIndex) = ParseElfObjectReadSectionHeaders(bytes);
        byte[] sectionNames = ReadStringTable(bytes, sections[sectionNamesIndex]);
        (int textSectionIndex, ElfSectionHeader symtab) = ParseElfObjectFindTextAndSymtab(sections, sectionNames);
        byte[] symbolStrings = ReadStringTable(bytes, sections[checked((int)symtab.Link)]);
        ulong textVa = ElfBaseVa + (ulong)PageSize;
        ulong objectTextVa = textVa + LinuxTrampolineLength;
        List<(ulong Address, ulong Size, string Name)> entries = [];
        int count = symtab.EntrySize == 0 ? 0 : checked((int)(symtab.Size / symtab.EntrySize));
        for (int i = 0; i < count; i++)
        {
            int offset = checked((int)symtab.Offset + i * (int)symtab.EntrySize);
            byte info = bytes[offset + 4];
            ushort sectionIndex = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 6, 2));
            const int symbolTypeFunction = 2;
            if ((info & 0xF) != symbolTypeFunction || sectionIndex != textSectionIndex)
            {
                continue;
            }

            uint nameOffset = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4));
            ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 8, 8));
            ulong size = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 16, 8));
            entries.Add((objectTextVa + value, size, ReadElfString(symbolStrings, nameOffset)));
        }

        entries.Sort(static (left, right) => left.Address.CompareTo(right.Address));
        var text = new StringBuilder();
        AppendLinkMapLine(text, textVa, LinuxTrampolineLength, "__ashes_process_entry");
        foreach ((ulong address, ulong size, string name) in entries)
        {
            AppendLinkMapLine(text, address, size, name);
        }

        return text.ToString();
    }

    private static void AppendLinkMapLine(StringBuilder text, ulong address, ulong size, string name)
    {
        text.Append(address.ToString("x", CultureInfo.InvariantCulture))
            .Append(' ')
            .Append(size.ToString("x", CultureInfo.InvariantCulture))
            .Append(' ')
            .Append(name)
            .Append('\n');
    }
}
