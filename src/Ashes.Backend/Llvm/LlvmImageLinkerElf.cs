using System.Buffers.Binary;
using System.Text;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmImageLinker
{
    private const ulong ElfSectionFlagAlloc = 0x2;
    private const ulong ElfSectionFlagExecutable = 0x4;
    private const ulong ElfSectionFlagTls = 0x400;
    private const uint SectionTypeRela = 4;
    private const uint SectionTypeNoBits = 8;
    private const uint SectionTypeRel = 9;
    private const int PageSize = 0x1000;
    private const ulong ElfBaseVa = 0x400000;
    private const int LinuxTrampolineLength = 20;
    private const int LinuxImportStubLength = 6;
    private const uint ElfRelocX86_64_64 = 1;
    private const uint ElfRelocX86_64Pc32 = 2;
    private const uint ElfRelocX86_64Plt32 = 4;
    private const uint ElfRelocX86_64GlobDat = 6;
    private const uint ElfRelocX86_64_32 = 10;
    private const uint ElfRelocX86_64_32S = 11;
    private const uint ElfRelocX86_64GotPcRelX = 41;
    private const uint ElfRelocX86_64RexGotPcRelX = 42;
    private const uint ElfProgramTypeLoad = 1;
    private const uint ElfProgramTypeDynamic = 2;
    private const uint ElfProgramTypeInterp = 3;
    private const uint ElfProgramTypeTls = 7;
    private const long ElfDynamicTagNull = 0;
    private const long ElfDynamicTagNeeded = 1;
    private const long ElfDynamicTagRunPath = 29;
    private const long ElfDynamicTagHash = 4;
    private const long ElfDynamicTagStrtab = 5;
    private const long ElfDynamicTagSymtab = 6;
    private const long ElfDynamicTagRela = 7;
    private const long ElfDynamicTagRelasz = 8;
    private const long ElfDynamicTagRelaent = 9;
    private const long ElfDynamicTagStrsz = 10;
    private const long ElfDynamicTagSyment = 11;
    private const int Elf64SymSize = 24;
    private const int Elf64RelaSize = 24;
    private const byte ElfSymbolBindGlobal = 1;
    private const byte ElfSymbolTypeFunc = 2;
    private const string LinuxDynamicLoaderPath = "/lib64/ld-linux-x86-64.so.2";

    // Every Ashes-produced Linux executable that dynamically links anything (even a built-in libc
    // symbol) searches its own directory first, so a program's `external ... = "sym@lib.so"` can
    // resolve a library placed next to the executable without depending on the host's install
    // state. The compiler makes no promise about *which* libraries live there or about their own
    // transitive dependencies — placing the file (and satisfying whatever it itself needs) is the
    // Ashes program author's responsibility, exactly like the compiler's own build stages
    // libLLVM.so and its dependencies next to the compiler executable.
    private const string LinuxDynamicRunPath = "$ORIGIN";

    private static readonly IReadOnlyDictionary<string, string> LinuxDynamicImportLibraries =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["getenv"] = "libc.so.6",
            ["getcwd"] = "libc.so.6",
            ["getpid"] = "libc.so.6",
            ["strlen"] = "libc.so.6",
            ["memchr"] = "libc.so.6",
            ["memmove"] = "libc.so.6",
            ["__errno_location"] = "libc.so.6",
            ["calloc"] = "libc.so.6",
            ["clock_gettime"] = "libc.so.6",
            ["chmod"] = "libc.so.6",
            ["close"] = "libc.so.6",
            ["explicit_bzero"] = "libc.so.6",
            ["fclose"] = "libc.so.6",
            ["fopen"] = "libc.so.6",
            ["fread"] = "libc.so.6",
            ["free"] = "libc.so.6",
            ["fdopendir"] = "libc.so.6",
            ["fseek"] = "libc.so.6",
            ["ftell"] = "libc.so.6",
            ["fwrite"] = "libc.so.6",
            ["getauxval"] = "libc.so.6",
            ["gmtime_r"] = "libc.so.6",
            ["inet_pton"] = "libc.so.6",
            ["printf"] = "libc.so.6",
            ["pthread_attr_destroy"] = "libc.so.6",
            ["pthread_attr_init"] = "libc.so.6",
            ["pthread_attr_setstacksize"] = "libc.so.6",
            ["pthread_create"] = "libc.so.6",
            ["pthread_join"] = "libc.so.6",
            ["readlink"] = "libc.so.6",
            ["readdir"] = "libc.so.6",
            ["closedir"] = "libc.so.6",
            ["mkdir"] = "libc.so.6",
            ["lstat"] = "libc.so.6",
            ["malloc"] = "libc.so.6",
            ["nftw"] = "libc.so.6",
            ["open"] = "libc.so.6",
            ["qsort"] = "libc.so.6",
            ["realloc"] = "libc.so.6",
            ["puts"] = "libc.so.6",
            ["remove"] = "libc.so.6",
            ["rename"] = "libc.so.6",
            ["setbuf"] = "libc.so.6",
            ["snprintf"] = "libc.so.6",
            ["strchr"] = "libc.so.6",
            ["strcmp"] = "libc.so.6",
            ["strstr"] = "libc.so.6",
            ["syscall"] = "libc.so.6",
            ["time"] = "libc.so.6",
            ["vsnprintf"] = "libc.so.6",
            ["wcslen"] = "libc.so.6",
            ["__divti3"] = "libgcc_s.so.1",
            ["__modti3"] = "libgcc_s.so.1",
            ["__udivti3"] = "libgcc_s.so.1",
            ["__umodti3"] = "libgcc_s.so.1",
        };

    private const int ElfHeaderSize = 64;
    private const int ElfProgramHeaderSize = 56;

    public static byte[] LinkLinuxExecutable(
        byte[] objectBytes,
        string entrySymbolName,
        LinkedImagePayload? linkedPayload = null,
        IReadOnlyDictionary<string, string>? externalLibraries = null)
    {
        ulong textVa = ElfBaseVa + (ulong)PageSize;
        ulong objectTextVa = textVa + LinuxTrampolineLength;
        var parsed = ParseElfObject(objectBytes, entrySymbolName);
        List<LinuxDynamicImport> imports = CollectLinuxDynamicImports(objectBytes, parsed, externalLibraries);
        int textFileOffset = PageSize;
        int codeLength = LinuxTrampolineLength + parsed.TextBytes.Length + imports.Count * LinuxImportStubLength;
        int dataFileOffset = Align(textFileOffset + codeLength, PageSize);
        ulong dataVa = ElfBaseVa + (ulong)dataFileOffset;
        var laidOutData = LayoutElfAllocatedSections(parsed.AllocatedSections, dataVa);
        var sectionBaseVas = new Dictionary<int, ulong>(laidOutData.SectionBaseVas);
        foreach (var debugSection in parsed.DebugSections)
        {
            // Non-ALLOC debug sections keep a zero section base in the final image.
            // DWARF section-relative references then resolve to raw offsets.
            sectionBaseVas[debugSection.SectionIndex] = 0;
        }

        int importDataOffset = Align(laidOutData.DataBytes.Length, 8);
        LinuxDynamicImportLayout importLayout = imports.Count == 0
            ? LinuxDynamicImportLayout.Empty
            : BuildLinuxDynamicImportLayout(imports, dataVa, checked((uint)importDataOffset), objectTextVa + (ulong)parsed.TextBytes.Length);

        var externalSymbolVas = new Dictionary<string, ulong>(importLayout.ImportStubVas, StringComparer.Ordinal);
        List<LinkerDataSegment> extraDataSegments = LinkLinuxExecutableCollectExtraDataSegments(
            linkedPayload, importLayout, importDataOffset, laidOutData.DataBytes.Length, dataVa, externalSymbolVas);

        LinkLinuxExecutableApplyRelocations(
            objectBytes, parsed, laidOutData.DataBytes, dataVa, objectTextVa, sectionBaseVas, externalSymbolVas);

        byte[] codeBytes = BuildLinuxTrampoline(parsed.EntryOffsetInText)
            .Concat(parsed.TextBytes)
            .Concat(importLayout.StubBytes)
            .ToArray();

        byte[] finalDataBytes = extraDataSegments.Count == 0
            ? laidOutData.DataBytes
            : BuildLinuxDataBytes(laidOutData.DataBytes, extraDataSegments);

        return LinkLinuxExecutableEmitImage(
            parsed, imports.Count > 0, importLayout, codeBytes, finalDataBytes,
            textVa, textFileOffset, dataFileOffset, dataVa);
    }

    private static List<LinkerDataSegment> LinkLinuxExecutableCollectExtraDataSegments(
        LinkedImagePayload? linkedPayload,
        LinuxDynamicImportLayout importLayout,
        int importDataOffset,
        int laidOutDataLength,
        ulong dataVa,
        Dictionary<string, ulong> externalSymbolVas)
    {
        var extraDataSegments = new List<LinkerDataSegment>();
        if (importLayout.Bytes.Length > 0)
        {
            extraDataSegments.Add(new LinkerDataSegment(importDataOffset, importLayout.Bytes));
        }

        int payloadDataOffset = importLayout.Bytes.Length > 0
            ? importDataOffset + importLayout.Bytes.Length
            : laidOutDataLength;
        if (linkedPayload is LinkedImagePayload payload)
        {
            payloadDataOffset = Align(payloadDataOffset, payload.Alignment);
            extraDataSegments.Add(new LinkerDataSegment(payloadDataOffset, payload.Bytes));
            ulong payloadStartVa = dataVa + (ulong)payloadDataOffset;
            externalSymbolVas[payload.StartSymbolName] = payloadStartVa;
            externalSymbolVas[payload.EndSymbolName] = payloadStartVa + (ulong)payload.Bytes.Length;
        }

        return extraDataSegments;
    }

    private static void LinkLinuxExecutableApplyRelocations(
        byte[] objectBytes,
        ParsedElfObject parsed,
        byte[] laidOutDataBytes,
        ulong dataVa,
        ulong objectTextVa,
        Dictionary<int, ulong> sectionBaseVas,
        Dictionary<string, ulong> externalSymbolVas)
    {
        ApplyElfTextRelocations(
            objectBytes,
            parsed.TextBytes,
            parsed.RelocationSections,
            parsed.SymbolTable,
            parsed.TextSectionIndex,
            objectTextVa,
            sectionBaseVas,
            externalSymbolVas);

        ApplyElfDebugRelocations(
            objectBytes,
            parsed.DebugSections,
            parsed.DebugRelocationSections,
            parsed.SymbolTable,
            parsed.TextSectionIndex,
            objectTextVa,
            sectionBaseVas,
            externalSymbolVas);

        // Patch relocations that live inside allocated data (e.g. `.rela.rodata` jump-table entries
        // holding absolute `.text` block addresses). These must run after the data layout assigns
        // every allocated section its final VA.
        ApplyElfAllocatedSectionRelocations(
            objectBytes,
            laidOutDataBytes,
            dataVa,
            parsed.AllocatedRelocationSections,
            parsed.SymbolTable,
            parsed.TextSectionIndex,
            objectTextVa,
            sectionBaseVas,
            externalSymbolVas);
    }

    private static byte[] LinkLinuxExecutableEmitImage(
        ParsedElfObject parsed,
        bool hasDynamicImports,
        LinuxDynamicImportLayout importLayout,
        byte[] codeBytes,
        byte[] finalDataBytes,
        ulong textVa,
        int textFileOffset,
        int dataFileOffset,
        ulong dataVa)
    {
        bool hasData = finalDataBytes.Length > 0;
        bool hasDebug = parsed.DebugSections.Count > 0;
        int programHeaderCount = 1 + (hasData ? 1 : 0) + (hasDynamicImports ? 2 : 0);

        int endOfLoadable = hasData
            ? dataFileOffset + finalDataBytes.Length
            : textFileOffset + codeBytes.Length;

        var debugLayout = LinkLinuxExecutableLayoutDebugMetadata(parsed, hasData, endOfLoadable);

        int totalSize = hasDebug
            ? debugLayout.SectionHeaderOffset + debugLayout.SectionHeaderCount * ElfSectionHeaderSize
            : endOfLoadable;

        var output = new byte[totalSize];
        WriteElf64Header(output, textVa, programHeaderCount,
            sectionHeaderOffset: hasDebug ? debugLayout.SectionHeaderOffset : 0,
            sectionHeaderCount: hasDebug ? debugLayout.SectionHeaderCount : 0,
            shstrtabIndex: hasDebug ? debugLayout.ShstrtabIndex : 0);

        LinkLinuxExecutableWriteProgramHeaders(
            output, hasData, hasDynamicImports, importLayout,
            codeBytes.Length, finalDataBytes.Length, textFileOffset, dataFileOffset, dataVa);

        // Write .text content
        Array.Copy(codeBytes, 0, output, textFileOffset, codeBytes.Length);

        // Write .data content
        if (hasData)
        {
            Array.Copy(finalDataBytes, 0, output, dataFileOffset, finalDataBytes.Length);
        }

        // Write debug sections and section headers
        if (hasDebug)
        {
            LinkLinuxExecutableWriteDebugSections(
                output, parsed, debugLayout, hasData, codeBytes, finalDataBytes,
                textVa, textFileOffset, dataVa, dataFileOffset);
        }

        return output;
    }

    private static (List<int> DebugFileOffsets, byte[] ShstrtabBytes, Dictionary<string, int> ShstrtabNameOffsets, int ShstrtabOffset, int SectionHeaderCount, int ShstrtabIndex, int SectionHeaderOffset)
        LinkLinuxExecutableLayoutDebugMetadata(ParsedElfObject parsed, bool hasData, int endOfLoadable)
    {
        // Layout debug sections after loadable content
        var debugFileOffsets = new List<int>();
        int debugCursor = endOfLoadable;
        foreach (var debugSection in parsed.DebugSections)
        {
            int align = checked((int)Math.Max(1, Math.Min(debugSection.Alignment, (ulong)int.MaxValue)));
            debugCursor = Align(debugCursor, align);
            debugFileOffsets.Add(debugCursor);
            debugCursor += debugSection.Bytes.Length;
        }

        // Build section header string table (.shstrtab)
        int shstrtabOffset = 0;
        byte[] shstrtabBytes = [];
        Dictionary<string, int> shstrtabNameOffsets = new(StringComparer.Ordinal);
        int sectionHeaderCount = 0;
        int shstrtabIndex = 0;
        int sectionHeaderOffset = 0;

        if (parsed.DebugSections.Count > 0)
        {
            (shstrtabBytes, shstrtabNameOffsets) = BuildSectionNameStringTable(hasData, parsed.DebugSections);
            shstrtabOffset = debugCursor;

            // Section header count: null + .text + (.data?) + debug sections + .shstrtab
            sectionHeaderCount = 1 + 1 + (hasData ? 1 : 0) + parsed.DebugSections.Count + 1;
            shstrtabIndex = sectionHeaderCount - 1; // .shstrtab is last

            sectionHeaderOffset = Align(shstrtabOffset + shstrtabBytes.Length, 8);
        }

        return (debugFileOffsets, shstrtabBytes, shstrtabNameOffsets, shstrtabOffset, sectionHeaderCount, shstrtabIndex, sectionHeaderOffset);
    }

    private static void LinkLinuxExecutableWriteProgramHeaders(
        byte[] output, bool hasData, bool hasDynamicImports, LinuxDynamicImportLayout importLayout,
        int codeLength, int dataLength, int textFileOffset, int dataFileOffset, ulong dataVa)
    {
        // Program header 1: headers + text (R+X).
        // Dynamic Linux executables need the ELF and program headers mapped so
        // the interpreter can walk them before transferring control to entry.
        WriteElf64ProgramHeader(output, 0,
            fileOffset: 0,
            virtualAddress: ElfBaseVa,
            fileSize: (ulong)(textFileOffset + codeLength),
            memorySize: (ulong)(textFileOffset + codeLength),
            flags: 0x05); // PF_R | PF_X

        if (hasData)
        {
            // Program header 2: data (R+W)
            WriteElf64ProgramHeader(output, 1,
                fileOffset: (ulong)dataFileOffset,
                virtualAddress: dataVa,
                fileSize: (ulong)dataLength,
                memorySize: (ulong)dataLength,
                flags: 0x06); // PF_R | PF_W
        }

        if (hasDynamicImports)
        {
            int interpHeaderIndex = hasData ? 2 : 1;
            int dynamicHeaderIndex = interpHeaderIndex + 1;
            WriteElf64ProgramHeader(output, interpHeaderIndex,
                fileOffset: (ulong)(dataFileOffset + importLayout.InterpDataOffset),
                virtualAddress: dataVa + importLayout.InterpDataOffset,
                fileSize: (ulong)importLayout.InterpByteCount,
                memorySize: (ulong)importLayout.InterpByteCount,
                flags: 0x04,
                type: ElfProgramTypeInterp,
                alignment: 1);
            WriteElf64ProgramHeader(output, dynamicHeaderIndex,
                fileOffset: (ulong)(dataFileOffset + importLayout.DynamicDataOffset),
                virtualAddress: dataVa + importLayout.DynamicDataOffset,
                fileSize: (ulong)importLayout.DynamicByteCount,
                memorySize: (ulong)importLayout.DynamicByteCount,
                flags: 0x06,
                type: ElfProgramTypeDynamic,
                alignment: 8);
        }
    }

    private static void LinkLinuxExecutableWriteDebugSections(
        byte[] output, ParsedElfObject parsed,
        (List<int> DebugFileOffsets, byte[] ShstrtabBytes, Dictionary<string, int> ShstrtabNameOffsets, int ShstrtabOffset, int SectionHeaderCount, int ShstrtabIndex, int SectionHeaderOffset) debugLayout,
        bool hasData, byte[] codeBytes, byte[] finalDataBytes,
        ulong textVa, int textFileOffset, ulong dataVa, int dataFileOffset)
    {
        for (int i = 0; i < parsed.DebugSections.Count; i++)
        {
            Array.Copy(parsed.DebugSections[i].Bytes, 0, output, debugLayout.DebugFileOffsets[i], parsed.DebugSections[i].Bytes.Length);
        }

        Array.Copy(debugLayout.ShstrtabBytes, 0, output, debugLayout.ShstrtabOffset, debugLayout.ShstrtabBytes.Length);

        LinkLinuxExecutableWriteSectionHeaders(
            output, parsed, hasData, debugLayout.SectionHeaderOffset,
            debugLayout.ShstrtabNameOffsets, debugLayout.DebugFileOffsets,
            debugLayout.ShstrtabOffset, debugLayout.ShstrtabBytes, codeBytes, finalDataBytes,
            textVa, textFileOffset, dataVa, dataFileOffset);
    }

    private static void LinkLinuxExecutableWriteSectionHeaders(
        byte[] output, ParsedElfObject parsed, bool hasData, int sectionHeaderOffset,
        Dictionary<string, int> shstrtabNameOffsets, List<int> debugFileOffsets,
        int shstrtabOffset, byte[] shstrtabBytes, byte[] codeBytes, byte[] finalDataBytes,
        ulong textVa, int textFileOffset, ulong dataVa, int dataFileOffset)
    {
        // Write section headers
        int shIdx = 0;

        // SHT_NULL entry
        WriteElf64SectionHeader(output, sectionHeaderOffset, shIdx++, 0, 0, 0, 0, 0, 0, 0);

        // .text
        WriteElf64SectionHeader(output, sectionHeaderOffset, shIdx++,
            nameOffset: (uint)shstrtabNameOffsets[".text"],
            type: 1, // SHT_PROGBITS
            flags: 0x06, // SHF_ALLOC | SHF_EXECINSTR
            fileOffset: (ulong)textFileOffset,
            size: (ulong)codeBytes.Length,
            addr: textVa,
            alignment: 16);

        // .data (if present)
        if (hasData)
        {
            WriteElf64SectionHeader(output, sectionHeaderOffset, shIdx++,
                nameOffset: (uint)shstrtabNameOffsets[".data"],
                type: 1, // SHT_PROGBITS
                flags: 0x03, // SHF_ALLOC | SHF_WRITE
                fileOffset: (ulong)dataFileOffset,
                size: (ulong)finalDataBytes.Length,
                addr: dataVa,
                alignment: 8);
        }

        // Debug sections
        for (int i = 0; i < parsed.DebugSections.Count; i++)
        {
            WriteElf64SectionHeader(output, sectionHeaderOffset, shIdx++,
                nameOffset: (uint)shstrtabNameOffsets[parsed.DebugSections[i].Name],
                type: 1, // SHT_PROGBITS
                flags: 0, // no flags (non-ALLOC)
                fileOffset: (ulong)debugFileOffsets[i],
                size: (ulong)parsed.DebugSections[i].Bytes.Length,
                addr: 0,
                alignment: Math.Max(1, parsed.DebugSections[i].Alignment));
        }

        // .shstrtab
        WriteElf64SectionHeader(output, sectionHeaderOffset, shIdx,
            nameOffset: (uint)shstrtabNameOffsets[".shstrtab"],
            type: 3, // SHT_STRTAB
            flags: 0,
            fileOffset: (ulong)shstrtabOffset,
            size: (ulong)shstrtabBytes.Length,
            addr: 0,
            alignment: 1);
    }

    private const int ElfSectionHeaderSize = 64;

    private static void WriteElf64Header(byte[] output, ulong entryPoint, int programHeaderCount,
        int sectionHeaderOffset = 0, int sectionHeaderCount = 0, int shstrtabIndex = 0)
    {
        // e_ident: magic, class, data, version, OS/ABI, padding
        output[0] = 0x7F;
        output[1] = (byte)'E';
        output[2] = (byte)'L';
        output[3] = (byte)'F';
        output[4] = 2;   // ELFCLASS64
        output[5] = 1;   // ELFDATA2LSB
        output[6] = 1;   // EV_CURRENT
        output[7] = 0;   // ELFOSABI_NONE
        // bytes 8..15 are padding (zero)

        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(16, 2), 2);  // e_type: ET_EXEC
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(18, 2), 62); // e_machine: EM_X86_64
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(20, 4), 1);  // e_version: EV_CURRENT
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(24, 8), entryPoint); // e_entry
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(32, 8), ElfHeaderSize); // e_phoff
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(40, 8), (ulong)sectionHeaderOffset);  // e_shoff
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(48, 4), 0);  // e_flags
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(52, 2), ElfHeaderSize);  // e_ehsize
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(54, 2), ElfProgramHeaderSize); // e_phentsize
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(56, 2), checked((ushort)programHeaderCount)); // e_phnum
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(58, 2), sectionHeaderCount > 0 ? (ushort)ElfSectionHeaderSize : (ushort)0);  // e_shentsize
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(60, 2), checked((ushort)sectionHeaderCount));  // e_shnum
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(62, 2), checked((ushort)shstrtabIndex));  // e_shstrndx
    }

    private static void WriteElf64ProgramHeader(byte[] output, int index,
        ulong fileOffset, ulong virtualAddress, ulong fileSize, ulong memorySize, uint flags,
        uint type = ElfProgramTypeLoad, ulong alignment = (ulong)PageSize)
    {
        int offset = ElfHeaderSize + index * ElfProgramHeaderSize;
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset, 4), type);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset + 4, 4), flags);     // p_flags
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 8, 8), fileOffset); // p_offset
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 16, 8), virtualAddress); // p_vaddr
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 24, 8), virtualAddress); // p_paddr
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 32, 8), fileSize);  // p_filesz
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 40, 8), memorySize); // p_memsz
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 48, 8), alignment); // p_align
    }

    private static void WriteElf64SectionHeader(byte[] output, int sectionHeaderTableOffset, int index,
        uint nameOffset, uint type, ulong flags, ulong fileOffset, ulong size, ulong addr, ulong alignment)
    {
        int offset = sectionHeaderTableOffset + index * ElfSectionHeaderSize;
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset, 4), nameOffset);       // sh_name
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset + 4, 4), type);         // sh_type
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 8, 8), flags);        // sh_flags
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 16, 8), addr);        // sh_addr
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 24, 8), fileOffset);  // sh_offset
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 32, 8), size);        // sh_size
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset + 40, 4), 0);           // sh_link
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset + 44, 4), 0);           // sh_info
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 48, 8), alignment);   // sh_addralign
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(offset + 56, 8), 0);           // sh_entsize
    }

    private static ParsedElfObject ParseElfObject(byte[] objectBytes, string entrySymbolName)
    {
        ReadOnlySpan<byte> bytes = objectBytes;
        (ElfSectionHeader[] sections, ushort sectionNamesIndex) = ParseElfObjectReadSectionHeaders(bytes);

        var sectionNames = ReadStringTable(bytes, sections[sectionNamesIndex]);
        (int textSectionIndex, ElfSectionHeader symtab) = ParseElfObjectFindTextAndSymtab(sections, sectionNames);

        var textSection = sections[textSectionIndex];
        byte[] textBytes = bytes.Slice(checked((int)textSection.Offset), checked((int)textSection.Size)).ToArray();
        var textRelocationSections = sections
            .Where(static section => (section.Type == SectionTypeRela || section.Type == SectionTypeRel) && section.Size != 0)
            .Where(section => section.Info == (uint)textSectionIndex)
            .ToList();

        var symbolStrings = ReadStringTable(bytes, sections[checked((int)symtab.Link)]);
        (List<ElfAllocatedSection> allocatedSections, List<ElfTlsSection> tlsSections, List<ElfDebugSection> debugSections, List<ElfSectionHeader> debugRelocationSections) =
            ParseElfObjectClassifySections(bytes, sections, sectionNames, textSectionIndex);

        // Relocations that target an allocated non-text section — most importantly `.rela.rodata`,
        // which carries the entries of a `switch` jump table (absolute `.text` block addresses).
        var allocatedSectionIndices = new HashSet<int>(allocatedSections.Select(static s => s.SectionIndex));
        var allocatedRelocationSections = sections
            .Where(static section => (section.Type == SectionTypeRela || section.Type == SectionTypeRel) && section.Size != 0)
            .Where(section => allocatedSectionIndices.Contains((int)section.Info))
            .ToList();

        int entryOffset = FindEntryOffset(bytes, symtab, symbolStrings, textSectionIndex, entrySymbolName);
        return new ParsedElfObject(
            TextBytes: textBytes,
            EntryOffsetInText: entryOffset,
            RelocationSections: textRelocationSections,
            SymbolTable: symtab,
            TextSectionIndex: textSectionIndex,
            AllocatedSections: allocatedSections,
            TlsSections: tlsSections,
            DebugSections: debugSections,
            DebugRelocationSections: debugRelocationSections,
            AllocatedRelocationSections: allocatedRelocationSections);
    }

    private static (ElfSectionHeader[] Sections, ushort SectionNamesIndex) ParseElfObjectReadSectionHeaders(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 64
            || bytes[0] != 0x7F
            || bytes[1] != (byte)'E'
            || bytes[2] != (byte)'L'
            || bytes[3] != (byte)'F')
        {
            throw new InvalidOperationException("LLVM did not emit a valid ELF object.");
        }

        if (bytes[4] != 2 || bytes[5] != 1)
        {
            throw new InvalidOperationException("Only ELF64 little-endian LLVM objects are supported.");
        }

        ulong sectionHeaderOffset = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(40, 8));
        ushort sectionHeaderEntrySize = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(58, 2));
        ushort sectionHeaderCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(60, 2));
        ushort sectionNamesIndex = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(62, 2));

        if (sectionHeaderEntrySize < 64 || sectionHeaderCount == 0)
        {
            throw new InvalidOperationException("LLVM object is missing ELF section headers.");
        }

        var sections = new ElfSectionHeader[sectionHeaderCount];
        for (int i = 0; i < sectionHeaderCount; i++)
        {
            int offset = checked((int)sectionHeaderOffset + i * sectionHeaderEntrySize);
            sections[i] = new ElfSectionHeader(
                NameOffset: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4)),
                Type: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 4, 4)),
                Flags: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 8, 8)),
                Offset: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 24, 8)),
                Size: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 32, 8)),
                Link: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 40, 4)),
                Info: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 44, 4)),
                AddressAlign: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 48, 8)),
                EntrySize: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 56, 8)));
        }

        return (sections, sectionNamesIndex);
    }

    private static (int TextSectionIndex, ElfSectionHeader Symtab) ParseElfObjectFindTextAndSymtab(
        ElfSectionHeader[] sections, byte[] sectionNames)
    {
        int textSectionIndex = -1;
        ElfSectionHeader? symtab = null;
        for (int i = 0; i < sections.Length; i++)
        {
            string name = ReadElfString(sectionNames, sections[i].NameOffset);
            if (string.Equals(name, ".text", StringComparison.Ordinal))
            {
                textSectionIndex = i;
            }
            else if (string.Equals(name, ".symtab", StringComparison.Ordinal))
            {
                symtab = sections[i];
            }
            else if ((sections[i].Flags & ElfSectionFlagExecutable) != 0 && sections[i].Size > 0)
            {
                // Only .text is mapped as code: a function placed here (LLVM moves one marked `cold`
                // to .text.unlikely) would crash the program when it is called.
                throw new InvalidOperationException($"LLVM object has code in section {name}, which the image linker does not map as code.");
            }
        }

        if (textSectionIndex < 0)
        {
            throw new InvalidOperationException("LLVM object did not contain a .text section.");
        }

        if (symtab is null)
        {
            throw new InvalidOperationException("LLVM object did not contain a symbol table.");
        }

        return (textSectionIndex, symtab.Value);
    }

    private static (List<ElfAllocatedSection> AllocatedSections, List<ElfTlsSection> TlsSections, List<ElfDebugSection> DebugSections, List<ElfSectionHeader> DebugRelocationSections)
        ParseElfObjectClassifySections(ReadOnlySpan<byte> bytes, ElfSectionHeader[] sections, byte[] sectionNames, int textSectionIndex)
    {
        var allocatedSections = new List<ElfAllocatedSection>();
        var tlsSections = new List<ElfTlsSection>();
        var debugSections = new List<ElfDebugSection>();
        var debugRelocationSections = new List<ElfSectionHeader>();
        for (int i = 0; i < sections.Length; i++)
        {
            if (i == textSectionIndex)
            {
                continue;
            }

            ElfSectionHeader section = sections[i];
            string sectionName = ReadElfString(sectionNames, section.NameOffset);

            if (section.Size == 0)
            {
                continue;
            }

            ParseElfObjectClassifySection(
                bytes, section, sectionName, i,
                allocatedSections, tlsSections, debugSections, debugRelocationSections);
        }

        return (allocatedSections, tlsSections, debugSections, debugRelocationSections);
    }

    private static void ParseElfObjectClassifySection(
        ReadOnlySpan<byte> bytes, ElfSectionHeader section, string sectionName, int sectionIndex,
        List<ElfAllocatedSection> allocatedSections, List<ElfTlsSection> tlsSections,
        List<ElfDebugSection> debugSections, List<ElfSectionHeader> debugRelocationSections)
    {
        // Collect debug sections (non-ALLOC, name starts with .debug)
        if (sectionName.StartsWith(".debug", StringComparison.Ordinal)
            && (section.Flags & ElfSectionFlagAlloc) == 0
            && section.Type != SectionTypeRela
            && section.Type != SectionTypeRel)
        {
            debugSections.Add(new ElfDebugSection(
                Name: sectionName,
                SectionIndex: sectionIndex,
                Bytes: bytes.Slice(checked((int)section.Offset), checked((int)section.Size)).ToArray(),
                Alignment: section.AddressAlign));
            return;
        }

        // DWARF sections commonly require relocation fixups. This linker copies
        // debug sections verbatim, so fail fast rather than emitting unusable
        // debug information when relocatable DWARF is present.
        if ((sectionName.StartsWith(".rela.debug", StringComparison.Ordinal)
                || sectionName.StartsWith(".rel.debug", StringComparison.Ordinal))
            && (section.Type == SectionTypeRela || section.Type == SectionTypeRel))
        {
            debugRelocationSections.Add(section);
            return;
        }

        if ((section.Flags & ElfSectionFlagAlloc) == 0)
        {
            return;
        }

        // Thread-local sections (.tdata/.tbss, SHF_TLS) are NOT placed at ordinary virtual
        // addresses: they form the TLS initialization template addressed via PT_TLS + TPREL,
        // so keep them out of the regular allocated-data layout. Only aarch64 emits these
        // (its per-thread arena is real ELF TLS); other targets have no SHF_TLS sections.
        if ((section.Flags & ElfSectionFlagTls) != 0)
        {
            tlsSections.Add(new ElfTlsSection(
                SectionIndex: sectionIndex,
                InitBytes: section.Type == SectionTypeNoBits
                    ? []
                    : bytes.Slice(checked((int)section.Offset), checked((int)section.Size)).ToArray(),
                Size: section.Size,
                Alignment: section.AddressAlign));
            return;
        }

        allocatedSections.Add(new ElfAllocatedSection(
            SectionIndex: sectionIndex,
            Bytes: section.Type == SectionTypeNoBits
                ? new byte[checked((int)section.Size)]
                : bytes.Slice(checked((int)section.Offset), checked((int)section.Size)).ToArray(),
            Alignment: section.AddressAlign));
    }

    private static void ApplyElfTextRelocations(
        ReadOnlySpan<byte> objectBytes,
        byte[] textBytes,
        List<ElfSectionHeader> relocationSections,
        ElfSectionHeader symtab,
        int textSectionIndex,
        ulong loadedTextVa,
        IReadOnlyDictionary<int, ulong> sectionBaseVas,
        IReadOnlyDictionary<string, ulong> importSymbolVas)
    {
        // Build a name-based lookup table for defined symbols so we can resolve
        // SHN_UNDEF (section 0) references produced by LLVM optimization passes.
        // These occur when LLVM inlines an internal function and then re-emits
        // a call to the external symbol (e.g. memcpy, memset).
        byte[] strtab = ReadStringTable(objectBytes, ReadElfSectionHeader(objectBytes, (int)symtab.Link));
        var definedSymbolVas = BuildDefinedSymbolTable(objectBytes, symtab, strtab, textSectionIndex, loadedTextVa, sectionBaseVas);

        foreach (ElfSectionHeader relocationSection in relocationSections)
        {
            if (relocationSection.EntrySize == 0)
            {
                throw new InvalidOperationException("LLVM ELF relocation section is missing entry size metadata.");
            }

            int count = checked((int)(relocationSection.Size / relocationSection.EntrySize));
            for (int i = 0; i < count; i++)
            {
                int offset = checked((int)relocationSection.Offset + i * (int)relocationSection.EntrySize);
                ulong relocOffset = BinaryPrimitives.ReadUInt64LittleEndian(objectBytes.Slice(offset, 8));
                ulong info = BinaryPrimitives.ReadUInt64LittleEndian(objectBytes.Slice(offset + 8, 8));
                long addend = relocationSection.Type == SectionTypeRela
                    ? BinaryPrimitives.ReadInt64LittleEndian(objectBytes.Slice(offset + 16, 8))
                    : 0;

                int symbolIndex = checked((int)(info >> 32));
                uint relocationType = unchecked((uint)info);
                ElfSymbol symbol = ReadElfSymbol(objectBytes, symtab, symbolIndex);
                long targetVa = checked((long)ResolveElfTargetVa(symbol, textSectionIndex, loadedTextVa, sectionBaseVas, strtab, definedSymbolVas, importSymbolVas) + addend);
                long placeVa = checked((long)loadedTextVa + (long)relocOffset);
                ApplyElfTextRelocationsPatch(textBytes, relocationType, relocOffset, targetVa, placeVa);
            }
        }
    }

    private static void ApplyElfTextRelocationsPatch(
        byte[] textBytes, uint relocationType, ulong relocOffset, long targetVa, long placeVa)
    {
        switch (relocationType)
        {
            case ElfRelocX86_64_64:
                {
                    // Absolute 64-bit: S + A.
                    Span<byte> patch64 = textBytes.AsSpan(checked((int)relocOffset), 8);
                    BinaryPrimitives.WriteInt64LittleEndian(patch64, targetVa);
                }
                break;
            case ElfRelocX86_64Pc32:
            case ElfRelocX86_64Plt32:
                {
                    // PLT32 is resolved identically to PC32 for static executables (S + A - P).
                    Span<byte> patch = textBytes.AsSpan(checked((int)relocOffset), 4);
                    BinaryPrimitives.WriteInt32LittleEndian(patch, checked((int)(targetVa - placeVa)));
                }
                break;
            case ElfRelocX86_64GotPcRelX:
            case ElfRelocX86_64RexGotPcRelX:
                {
                    // Relax foo@GOTPCREL(%rip) loads into a direct RIP-relative LEA.
                    // LLVM emits this for external-global address materialization.
                    Span<byte> patch = textBytes.AsSpan(checked((int)relocOffset), 4);
                    BinaryPrimitives.WriteInt32LittleEndian(patch, checked((int)(targetVa - placeVa)));

                    int opcodeOffset = checked((int)relocOffset - 2);
                    if (opcodeOffset >= 0 && textBytes[opcodeOffset] == 0x8B)
                    {
                        textBytes[opcodeOffset] = 0x8D;
                    }
                }
                break;
            case ElfRelocX86_64_32:
                {
                    Span<byte> patch = textBytes.AsSpan(checked((int)relocOffset), 4);
                    BinaryPrimitives.WriteUInt32LittleEndian(patch, checked((uint)targetVa));
                }
                break;
            case ElfRelocX86_64_32S:
                {
                    Span<byte> patch = textBytes.AsSpan(checked((int)relocOffset), 4);
                    BinaryPrimitives.WriteInt32LittleEndian(patch, checked((int)targetVa));
                }
                break;
            default:
                throw new InvalidOperationException($"LLVM ELF emitted unsupported .text relocation type {relocationType}.");
        }
    }

    /// <summary>
    /// Applies relocations whose target is an allocated data section (rather than <c>.text</c> or a
    /// debug section). The canonical case is a <c>switch</c> jump table in <c>.rodata</c>: each
    /// 8-byte entry is an absolute address of a <c>.text</c> basic block (<c>R_X86_64_64</c>) that
    /// the static linker must fill in. The patched bytes live in the laid-out data buffer at the
    /// target section's offset, which is known once the data layout has assigned section VAs.
    /// </summary>
    private static void ApplyElfAllocatedSectionRelocations(
        ReadOnlySpan<byte> objectBytes,
        byte[] dataBytes,
        ulong dataVa,
        List<ElfSectionHeader> relocationSections,
        ElfSectionHeader symtab,
        int textSectionIndex,
        ulong loadedTextVa,
        IReadOnlyDictionary<int, ulong> sectionBaseVas,
        IReadOnlyDictionary<string, ulong> importSymbolVas)
    {
        if (relocationSections.Count == 0)
        {
            return;
        }

        byte[] strtab = ReadStringTable(objectBytes, ReadElfSectionHeader(objectBytes, (int)symtab.Link));
        var definedSymbolVas = BuildDefinedSymbolTable(objectBytes, symtab, strtab, textSectionIndex, loadedTextVa, sectionBaseVas);

        foreach (ElfSectionHeader relocationSection in relocationSections)
        {
            if (relocationSection.EntrySize == 0)
            {
                throw new InvalidOperationException("LLVM ELF relocation section is missing entry size metadata.");
            }

            int targetSectionIndex = checked((int)relocationSection.Info);
            if (!sectionBaseVas.TryGetValue(targetSectionIndex, out ulong targetSectionVa))
            {
                continue;
            }

            int sectionOffsetInData = checked((int)(targetSectionVa - dataVa));
            int count = checked((int)(relocationSection.Size / relocationSection.EntrySize));
            for (int i = 0; i < count; i++)
            {
                int offset = checked((int)relocationSection.Offset + i * (int)relocationSection.EntrySize);
                ulong relocOffset = BinaryPrimitives.ReadUInt64LittleEndian(objectBytes.Slice(offset, 8));
                ulong info = BinaryPrimitives.ReadUInt64LittleEndian(objectBytes.Slice(offset + 8, 8));
                long addend = relocationSection.Type == SectionTypeRela
                    ? BinaryPrimitives.ReadInt64LittleEndian(objectBytes.Slice(offset + 16, 8))
                    : 0;

                int symbolIndex = checked((int)(info >> 32));
                uint relocationType = unchecked((uint)info);
                ElfSymbol symbol = ReadElfSymbol(objectBytes, symtab, symbolIndex);
                long targetVa = checked((long)ResolveElfTargetVa(symbol, textSectionIndex, loadedTextVa, sectionBaseVas, strtab, definedSymbolVas, importSymbolVas) + addend);
                int patchOffset = checked(sectionOffsetInData + (int)relocOffset);
                long placeVa = checked((long)targetSectionVa + (long)relocOffset);
                switch (relocationType)
                {
                    case ElfRelocX86_64_64:
                        BinaryPrimitives.WriteInt64LittleEndian(dataBytes.AsSpan(patchOffset, 8), targetVa);
                        break;
                    case ElfRelocX86_64_32:
                        BinaryPrimitives.WriteUInt32LittleEndian(dataBytes.AsSpan(patchOffset, 4), checked((uint)targetVa));
                        break;
                    case ElfRelocX86_64_32S:
                        BinaryPrimitives.WriteInt32LittleEndian(dataBytes.AsSpan(patchOffset, 4), checked((int)targetVa));
                        break;
                    case ElfRelocX86_64Pc32:
                    case ElfRelocX86_64Plt32:
                        BinaryPrimitives.WriteInt32LittleEndian(dataBytes.AsSpan(patchOffset, 4), checked((int)(targetVa - placeVa)));
                        break;
                    default:
                        throw new InvalidOperationException($"LLVM ELF emitted unsupported allocated-section relocation type {relocationType}.");
                }
            }
        }
    }

    private static void ApplyElfDebugRelocations(
        ReadOnlySpan<byte> objectBytes,
        IReadOnlyList<ElfDebugSection> debugSections,
        IReadOnlyList<ElfSectionHeader> relocationSections,
        ElfSectionHeader symtab,
        int textSectionIndex,
        ulong loadedTextVa,
        IReadOnlyDictionary<int, ulong> sectionBaseVas,
        IReadOnlyDictionary<string, ulong> importSymbolVas)
    {
        if (debugSections.Count == 0 || relocationSections.Count == 0)
        {
            return;
        }

        byte[] strtab = ReadStringTable(objectBytes, ReadElfSectionHeader(objectBytes, (int)symtab.Link));
        var definedSymbolVas = BuildDefinedSymbolTable(objectBytes, symtab, strtab, textSectionIndex, loadedTextVa, sectionBaseVas);
        var debugSectionBytesByIndex = debugSections.ToDictionary(
            static section => section.SectionIndex,
            static section => section.Bytes);

        foreach (ElfSectionHeader relocationSection in relocationSections)
        {
            if (!debugSectionBytesByIndex.TryGetValue(checked((int)relocationSection.Info), out byte[]? targetSectionBytes))
            {
                throw new InvalidOperationException(
                    $"LLVM ELF debug relocation section targeted unknown section index {relocationSection.Info}.");
            }

            ulong targetSectionBase = sectionBaseVas[checked((int)relocationSection.Info)];
            ApplyElfRelocationsToSection(
                objectBytes,
                targetSectionBytes,
                relocationSection,
                symtab,
                textSectionIndex,
                loadedTextVa,
                targetSectionBase,
                sectionBaseVas,
                strtab,
                definedSymbolVas,
                importSymbolVas,
                ".debug");
        }
    }

    private static void ApplyElfRelocationsToSection(
        ReadOnlySpan<byte> objectBytes,
        byte[] targetSectionBytes,
        ElfSectionHeader relocationSection,
        ElfSectionHeader symtab,
        int textSectionIndex,
        ulong loadedTextVa,
        ulong targetSectionBase,
        IReadOnlyDictionary<int, ulong> sectionBaseVas,
        byte[] strtab,
        IReadOnlyDictionary<string, ulong> definedSymbolVas,
        IReadOnlyDictionary<string, ulong> importSymbolVas,
        string sectionLabel)
    {
        if (relocationSection.EntrySize == 0)
        {
            throw new InvalidOperationException("LLVM ELF relocation section is missing entry size metadata.");
        }

        int count = checked((int)(relocationSection.Size / relocationSection.EntrySize));
        for (int i = 0; i < count; i++)
        {
            int offset = checked((int)relocationSection.Offset + i * (int)relocationSection.EntrySize);
            ulong relocOffset = BinaryPrimitives.ReadUInt64LittleEndian(objectBytes.Slice(offset, 8));
            ulong info = BinaryPrimitives.ReadUInt64LittleEndian(objectBytes.Slice(offset + 8, 8));
            long addend = relocationSection.Type == SectionTypeRela
                ? BinaryPrimitives.ReadInt64LittleEndian(objectBytes.Slice(offset + 16, 8))
                : 0;

            int symbolIndex = checked((int)(info >> 32));
            uint relocationType = unchecked((uint)info);
            ElfSymbol symbol = ReadElfSymbol(objectBytes, symtab, symbolIndex);
            long targetVa = checked((long)ResolveElfTargetVa(symbol, textSectionIndex, loadedTextVa, sectionBaseVas, strtab, definedSymbolVas, importSymbolVas) + addend);
            long placeVa = checked((long)targetSectionBase + (long)relocOffset);

            ApplyElfRelocationsToSectionPatch(targetSectionBytes, relocationType, relocOffset, targetVa, placeVa, sectionLabel);
        }
    }

    private static void ApplyElfRelocationsToSectionPatch(
        byte[] targetSectionBytes, uint relocationType, ulong relocOffset, long targetVa, long placeVa, string sectionLabel)
    {
        switch (relocationType)
        {
            // Absolute relocations are patched identically on both architectures; the
            // aarch64 cases appear in debug sections linked through this shared path.
            case ElfRelocX86_64_64:
            case ElfRelocAArch64Abs64:
                {
                    Span<byte> patch64 = targetSectionBytes.AsSpan(checked((int)relocOffset), 8);
                    BinaryPrimitives.WriteInt64LittleEndian(patch64, targetVa);
                }
                break;
            case ElfRelocX86_64Pc32:
            case ElfRelocX86_64Plt32:
                {
                    Span<byte> patch = targetSectionBytes.AsSpan(checked((int)relocOffset), 4);
                    BinaryPrimitives.WriteInt32LittleEndian(patch, checked((int)(targetVa - placeVa)));
                }
                break;
            case ElfRelocX86_64GotPcRelX:
            case ElfRelocX86_64RexGotPcRelX:
                {
                    Span<byte> patch = targetSectionBytes.AsSpan(checked((int)relocOffset), 4);
                    BinaryPrimitives.WriteInt32LittleEndian(patch, checked((int)(targetVa - placeVa)));

                    int opcodeOffset = checked((int)relocOffset - 2);
                    if (opcodeOffset >= 0 && targetSectionBytes[opcodeOffset] == 0x8B)
                    {
                        targetSectionBytes[opcodeOffset] = 0x8D;
                    }
                }
                break;
            case ElfRelocX86_64_32:
            case ElfRelocAArch64Abs32:
                {
                    Span<byte> patch = targetSectionBytes.AsSpan(checked((int)relocOffset), 4);
                    BinaryPrimitives.WriteUInt32LittleEndian(patch, checked((uint)targetVa));
                }
                break;
            case ElfRelocX86_64_32S:
                {
                    Span<byte> patch = targetSectionBytes.AsSpan(checked((int)relocOffset), 4);
                    BinaryPrimitives.WriteInt32LittleEndian(patch, checked((int)targetVa));
                }
                break;
            default:
                throw new InvalidOperationException($"LLVM ELF emitted unsupported {sectionLabel} relocation type {relocationType}.");
        }
    }

    /// <summary>
    /// Builds a dictionary mapping symbol names to their resolved VAs for all
    /// defined symbols in the object file. Used to resolve SHN_UNDEF references
    /// by name when LLVM optimization passes re-introduce external calls to
    /// symbols that are actually defined in the module (e.g. memcpy, memset).
    /// </summary>
    private static Dictionary<string, ulong> BuildDefinedSymbolTable(
        ReadOnlySpan<byte> objectBytes,
        ElfSectionHeader symtab,
        byte[] strtab,
        int textSectionIndex,
        ulong loadedTextVa,
        IReadOnlyDictionary<int, ulong> sectionBaseVas)
    {
        var result = new Dictionary<string, ulong>(StringComparer.Ordinal);
        int symbolCount = checked((int)(symtab.Size / symtab.EntrySize));
        for (int i = 0; i < symbolCount; i++)
        {
            ElfSymbol sym = ReadElfSymbol(objectBytes, symtab, i);
            if (sym.SectionIndex == 0)
            {
                continue; // skip undefined symbols
            }

            string name = ReadNullTerminatedString(strtab, (int)sym.NameIndex);
            if (name.Length == 0)
            {
                continue;
            }

            ulong va;
            if (sym.SectionIndex == textSectionIndex)
            {
                va = loadedTextVa + sym.Value;
            }
            else if (sectionBaseVas.TryGetValue(sym.SectionIndex, out ulong baseVa))
            {
                va = baseVa + sym.Value;
            }
            else
            {
                continue; // symbol in an unloaded section
            }

            result.TryAdd(name, va);
        }

        return result;
    }

    private static string ReadNullTerminatedString(byte[] strtab, int offset)
    {
        if (offset < 0 || offset >= strtab.Length)
        {
            return string.Empty;
        }

        int end = offset;
        while (end < strtab.Length && strtab[end] != 0)
        {
            end++;
        }

        return System.Text.Encoding.UTF8.GetString(strtab, offset, end - offset);
    }

    private static ulong ResolveElfTargetVa(
        ElfSymbol symbol,
        int textSectionIndex,
        ulong loadedTextVa,
        IReadOnlyDictionary<int, ulong> sectionBaseVas,
        byte[] strtab,
        IReadOnlyDictionary<string, ulong> definedSymbolVas,
        IReadOnlyDictionary<string, ulong>? importSymbolVas = null)
    {
        if (symbol.SectionIndex == textSectionIndex)
        {
            return loadedTextVa + symbol.Value;
        }

        if (sectionBaseVas.TryGetValue(symbol.SectionIndex, out ulong sectionBaseVa))
        {
            return sectionBaseVa + symbol.Value;
        }

        // SHN_UNDEF (section 0): look up by name in the defined symbol table.
        // This handles LLVM passes that inline an internal function definition
        // and then re-emit calls to the external symbol name.
        if (symbol.SectionIndex == 0)
        {
            string name = ReadNullTerminatedString(strtab, (int)symbol.NameIndex);
            if (definedSymbolVas.TryGetValue(name, out ulong va))
            {
                return va;
            }

            if (importSymbolVas is not null && importSymbolVas.TryGetValue(name, out ulong importVa))
            {
                return importVa;
            }

            throw new InvalidOperationException($"LLVM ELF text relocation references undefined symbol '{name}' (section 0) with no local definition.");
        }

        throw new InvalidOperationException($"LLVM ELF text relocation targeted unsupported section {symbol.SectionIndex}.");
    }

    private static ElfSymbol ReadElfSymbol(ReadOnlySpan<byte> bytes, ElfSectionHeader symtab, int symbolIndex)
    {
        if (symtab.EntrySize == 0)
        {
            throw new InvalidOperationException("LLVM symbol table is missing entry size metadata.");
        }

        int offset = checked((int)symtab.Offset + symbolIndex * (int)symtab.EntrySize);
        return new ElfSymbol(
            NameIndex: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4)),
            SectionIndex: BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 6, 2)),
            Value: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 8, 8)));
    }

    private static byte[] ReadStringTable(ReadOnlySpan<byte> bytes, ElfSectionHeader section)
    {
        return bytes.Slice(checked((int)section.Offset), checked((int)section.Size)).ToArray();
    }

    private static ElfSectionHeader ReadElfSectionHeader(ReadOnlySpan<byte> bytes, int index)
    {
        ulong sectionHeaderOffset = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(40, 8));
        ushort sectionHeaderEntrySize = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(58, 2));
        int offset = checked((int)sectionHeaderOffset + index * sectionHeaderEntrySize);
        return new ElfSectionHeader(
            NameOffset: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4)),
            Type: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 4, 4)),
            Flags: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 8, 8)),
            Offset: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 24, 8)),
            Size: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 32, 8)),
            Link: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 40, 4)),
            Info: BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 44, 4)),
            AddressAlign: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 48, 8)),
            EntrySize: BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 56, 8)));
    }

    private static int FindEntryOffset(ReadOnlySpan<byte> bytes, ElfSectionHeader symtab, byte[] symbolStrings, int textSectionIndex, string entrySymbolName)
    {
        if (symtab.EntrySize == 0)
        {
            throw new InvalidOperationException("LLVM symbol table is missing entry size metadata.");
        }

        int count = checked((int)(symtab.Size / symtab.EntrySize));
        for (int i = 0; i < count; i++)
        {
            int offset = checked((int)symtab.Offset + i * (int)symtab.EntrySize);
            uint nameOffset = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4));
            ushort sectionIndex = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 6, 2));
            ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset + 8, 8));
            string name = ReadElfString(symbolStrings, nameOffset);
            if (string.Equals(name, entrySymbolName, StringComparison.Ordinal))
            {
                if (sectionIndex != textSectionIndex)
                {
                    throw new InvalidOperationException($"LLVM entry symbol '{entrySymbolName}' was not emitted in the .text section.");
                }

                return checked((int)value);
            }
        }

        throw new InvalidOperationException($"LLVM object did not define the '{entrySymbolName}' entry symbol.");
    }

    private static List<LinuxDynamicImport> CollectLinuxDynamicImports(
        ReadOnlySpan<byte> objectBytes,
        ParsedElfObject parsed,
        IReadOnlyDictionary<string, string>? externalLibraries = null)
    {
        byte[] strtab = ReadStringTable(objectBytes, ReadElfSectionHeader(objectBytes, (int)parsed.SymbolTable.Link));
        int symbolCount = checked((int)(parsed.SymbolTable.Size / parsed.SymbolTable.EntrySize));
        var definedNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < symbolCount; i++)
        {
            ElfSymbol symbol = ReadElfSymbol(objectBytes, parsed.SymbolTable, i);
            if (symbol.SectionIndex == 0)
            {
                continue;
            }

            string name = ReadNullTerminatedString(strtab, (int)symbol.NameIndex);
            if (name.Length != 0)
            {
                definedNames.Add(name);
            }
        }

        var imports = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < symbolCount; i++)
        {
            ElfSymbol symbol = ReadElfSymbol(objectBytes, parsed.SymbolTable, i);
            if (symbol.SectionIndex != 0)
            {
                continue;
            }

            string name = ReadNullTerminatedString(strtab, (int)symbol.NameIndex);
            if (name.Length == 0 || definedNames.Contains(name) || !TryGetLinuxDynamicImportLibrary(name, externalLibraries, out string? libraryName) || libraryName is null)
            {
                continue;
            }

            imports.TryAdd(name, libraryName);
        }

        var orderedImports = imports
            .OrderBy(static pair => pair.Value, StringComparer.Ordinal)
            .ThenBy(static pair => pair.Key, StringComparer.Ordinal)
            .ToArray();
        var result = new List<LinuxDynamicImport>(orderedImports.Length);
        for (int i = 0; i < orderedImports.Length; i++)
        {
            result.Add(new LinuxDynamicImport(orderedImports[i].Key, orderedImports[i].Value, i + 1));
        }

        return result;
    }

    // The libc thread functions the parallel runtime imports when its workers are libc threads.
    // They follow from that choice, so they never count toward making it.
    private static readonly HashSet<string> LinuxWorkerThreadImports = new(StringComparer.Ordinal)
    {
        "pthread_attr_destroy",
        "pthread_attr_init",
        "pthread_attr_setstacksize",
        "pthread_create",
        "pthread_join",
    };

    /// <summary>
    /// Whether the executable linked from <paramref name="objectBytes"/> imports anything from a
    /// shared library besides the parallel runtime's own thread functions: then the dynamic loader
    /// runs, every loaded library reaches libc, and libc's per-thread state is live in the process.
    /// </summary>
    internal static bool LinuxObjectLoadsSharedLibraries(byte[] objectBytes, IReadOnlyDictionary<string, string>? externalLibraries)
    {
        ParsedElfObject parsed = ParseElfObject(objectBytes, "entry");
        foreach (LinuxDynamicImport import in CollectLinuxDynamicImports(objectBytes, parsed, externalLibraries))
        {
            if (!LinuxWorkerThreadImports.Contains(import.SymbolName))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetLinuxDynamicImportLibrary(string symbolName, IReadOnlyDictionary<string, string>? externalLibraries, out string? libraryName)
    {
        if (externalLibraries is not null && externalLibraries.TryGetValue(symbolName, out libraryName))
        {
            return true;
        }

        return LinuxDynamicImportLibraries.TryGetValue(symbolName, out libraryName);
    }

    private static byte[] BuildLinuxDataBytes(byte[] existingDataBytes, IReadOnlyList<LinkerDataSegment> segments)
    {
        int totalLength = existingDataBytes.Length;
        foreach (LinkerDataSegment segment in segments)
        {
            totalLength = Math.Max(totalLength, checked(segment.Offset + segment.Bytes.Length));
        }

        var output = new byte[totalLength];
        Array.Copy(existingDataBytes, 0, output, 0, existingDataBytes.Length);
        foreach (LinkerDataSegment segment in segments)
        {
            Array.Copy(segment.Bytes, 0, output, segment.Offset, segment.Bytes.Length);
        }

        return output;
    }

    private static LinuxDynamicImportLayout BuildLinuxDynamicImportLayout(
        IReadOnlyList<LinuxDynamicImport> imports,
        ulong dataVa,
        uint dataOffset,
        ulong stubBaseVa)
    {
        var importStubVas = new Dictionary<string, ulong>(StringComparer.Ordinal);
        var stream = new MemoryStream();

        uint interpDataOffset = dataOffset;
        byte[] interpBytes = Encoding.ASCII.GetBytes(LinuxDynamicLoaderPath + "\0");
        stream.Write(interpBytes);
        AlignImportStream(stream, 8);

        (string[] libraries, byte[] dynstrBytes, Dictionary<string, int> dynstrOffsets) =
            BuildLinuxDynamicImportLayoutStringTable(imports);

        (uint gotDataOffset, uint dynamicDataOffset, byte[] dynamicBytes) = BuildLinuxDynamicImportLayoutSections(
            stream, imports, libraries, dynstrBytes, dynstrOffsets, dataVa, dataOffset);

        byte[] importBytes = stream.ToArray();
        byte[] stubBytes = BuildLinuxDynamicImportLayoutStubs(imports, stubBaseVa, dataVa, gotDataOffset, importStubVas);

        return new LinuxDynamicImportLayout(
            StubBytes: stubBytes,
            Bytes: importBytes,
            ImportStubVas: importStubVas,
            InterpDataOffset: interpDataOffset,
            InterpByteCount: checked((uint)interpBytes.Length),
            DynamicDataOffset: dynamicDataOffset,
            DynamicByteCount: checked((uint)dynamicBytes.Length));
    }

    private static (string[] Libraries, byte[] DynstrBytes, Dictionary<string, int> DynstrOffsets)
        BuildLinuxDynamicImportLayoutStringTable(IReadOnlyList<LinuxDynamicImport> imports)
    {
        string[] libraries = imports.Select(static import => import.LibraryName).Distinct(StringComparer.Ordinal).ToArray();
        var dynstrStream = new MemoryStream();
        dynstrStream.WriteByte(0);
        var dynstrOffsets = new Dictionary<string, int>(StringComparer.Ordinal);
        dynstrOffsets[LinuxDynamicRunPath] = checked((int)dynstrStream.Position);
        dynstrStream.Write(Encoding.ASCII.GetBytes(LinuxDynamicRunPath + "\0"));
        foreach (string library in libraries)
        {
            dynstrOffsets[library] = checked((int)dynstrStream.Position);
            dynstrStream.Write(Encoding.ASCII.GetBytes(library + "\0"));
        }

        foreach (LinuxDynamicImport import in imports)
        {
            dynstrOffsets[import.SymbolName] = checked((int)dynstrStream.Position);
            dynstrStream.Write(Encoding.ASCII.GetBytes(import.SymbolName + "\0"));
        }

        return (libraries, dynstrStream.ToArray(), dynstrOffsets);
    }

    private static (uint GotDataOffset, uint DynamicDataOffset, byte[] DynamicBytes) BuildLinuxDynamicImportLayoutSections(
        MemoryStream stream,
        IReadOnlyList<LinuxDynamicImport> imports,
        string[] libraries,
        byte[] dynstrBytes,
        Dictionary<string, int> dynstrOffsets,
        ulong dataVa,
        uint dataOffset)
    {
        byte[] dynsymBytes = BuildLinuxDynamicSymbolTable(imports, dynstrOffsets);
        byte[] hashBytes = BuildLinuxElfHash(imports);

        uint hashDataOffset = dataOffset + checked((uint)stream.Position);
        stream.Write(hashBytes);
        AlignImportStream(stream, 8);

        uint dynstrDataOffset = dataOffset + checked((uint)stream.Position);
        stream.Write(dynstrBytes);
        AlignImportStream(stream, 8);

        uint dynsymDataOffset = dataOffset + checked((uint)stream.Position);
        stream.Write(dynsymBytes);
        AlignImportStream(stream, 8);

        uint gotDataOffset = dataOffset + checked((uint)stream.Position);
        stream.Write(new byte[imports.Count * 8]);
        AlignImportStream(stream, 8);

        uint relaDataOffset = dataOffset + checked((uint)stream.Position);
        byte[] relaBytes = BuildLinuxGlobalDataRelocations(imports, dataVa + gotDataOffset);
        stream.Write(relaBytes);
        AlignImportStream(stream, 8);

        uint dynamicDataOffset = dataOffset + checked((uint)stream.Position);
        byte[] dynamicBytes = BuildLinuxDynamicTable(
            libraries,
            dynstrOffsets,
            dataVa + hashDataOffset,
            dataVa + dynstrDataOffset,
            dynstrBytes.Length,
            dataVa + dynsymDataOffset,
            dataVa + relaDataOffset,
            relaBytes.Length);
        stream.Write(dynamicBytes);

        return (gotDataOffset, dynamicDataOffset, dynamicBytes);
    }

    private static byte[] BuildLinuxDynamicImportLayoutStubs(
        IReadOnlyList<LinuxDynamicImport> imports,
        ulong stubBaseVa,
        ulong dataVa,
        uint gotDataOffset,
        Dictionary<string, ulong> importStubVas)
    {
        byte[] stubBytes = new byte[imports.Count * LinuxImportStubLength];
        for (int i = 0; i < imports.Count; i++)
        {
            ulong stubVa = stubBaseVa + (ulong)(i * LinuxImportStubLength);
            ulong gotEntryVa = dataVa + gotDataOffset + (ulong)(i * 8);
            int disp32 = checked((int)(gotEntryVa - (stubVa + (ulong)LinuxImportStubLength)));
            int stubOffset = i * LinuxImportStubLength;
            stubBytes[stubOffset] = 0xFF;
            stubBytes[stubOffset + 1] = 0x25;
            BinaryPrimitives.WriteInt32LittleEndian(stubBytes.AsSpan(stubOffset + 2, 4), disp32);
            importStubVas[imports[i].SymbolName] = stubVa;
        }

        return stubBytes;
    }

    private static byte[] BuildLinuxDynamicSymbolTable(IReadOnlyList<LinuxDynamicImport> imports, IReadOnlyDictionary<string, int> dynstrOffsets)
    {
        var bytes = new byte[(imports.Count + 1) * Elf64SymSize];
        for (int i = 0; i < imports.Count; i++)
        {
            int offset = (i + 1) * Elf64SymSize;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), checked((uint)dynstrOffsets[imports[i].SymbolName]));
            bytes[offset + 4] = (byte)((ElfSymbolBindGlobal << 4) | ElfSymbolTypeFunc);
            bytes[offset + 5] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 6, 2), 0);
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset + 8, 8), 0);
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset + 16, 8), 0);
        }

        return bytes;
    }

    private static byte[] BuildLinuxGlobalDataRelocations(IReadOnlyList<LinuxDynamicImport> imports, ulong gotVa)
    {
        var bytes = new byte[imports.Count * Elf64RelaSize];
        for (int i = 0; i < imports.Count; i++)
        {
            int offset = i * Elf64RelaSize;
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset, 8), gotVa + (ulong)(i * 8));
            ulong info = ((ulong)imports[i].SymbolIndex << 32) | ElfRelocX86_64GlobDat;
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset + 8, 8), info);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(offset + 16, 8), 0);
        }

        return bytes;
    }

    private static byte[] BuildLinuxDynamicTable(
        IReadOnlyList<string> libraries,
        IReadOnlyDictionary<string, int> dynstrOffsets,
        ulong hashVa,
        ulong dynstrVa,
        int dynstrSize,
        ulong dynsymVa,
        ulong relaVa,
        int relaSize)
    {
        var entries = new List<(long Tag, ulong Value)>(libraries.Count + 9);
        foreach (string library in libraries)
        {
            entries.Add((ElfDynamicTagNeeded, checked((ulong)dynstrOffsets[library])));
        }

        entries.Add((ElfDynamicTagRunPath, checked((ulong)dynstrOffsets[LinuxDynamicRunPath])));
        entries.Add((ElfDynamicTagHash, hashVa));
        entries.Add((ElfDynamicTagStrtab, dynstrVa));
        entries.Add((ElfDynamicTagSymtab, dynsymVa));
        entries.Add((ElfDynamicTagStrsz, checked((ulong)dynstrSize)));
        entries.Add((ElfDynamicTagSyment, Elf64SymSize));
        entries.Add((ElfDynamicTagRela, relaVa));
        entries.Add((ElfDynamicTagRelasz, checked((ulong)relaSize)));
        entries.Add((ElfDynamicTagRelaent, Elf64RelaSize));
        entries.Add((ElfDynamicTagNull, 0));

        var bytes = new byte[entries.Count * 16];
        for (int i = 0; i < entries.Count; i++)
        {
            int offset = i * 16;
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(offset, 8), entries[i].Tag);
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset + 8, 8), entries[i].Value);
        }

        return bytes;
    }

    private static byte[] BuildLinuxElfHash(IReadOnlyList<LinuxDynamicImport> imports)
    {
        uint nbucket = checked((uint)Math.Max(1, imports.Count));
        uint nchain = checked((uint)(imports.Count + 1));
        var buckets = new uint[nbucket];
        var chains = new uint[nchain];
        foreach (LinuxDynamicImport import in imports)
        {
            uint symIndex = checked((uint)import.SymbolIndex);
            uint bucket = ElfHash(import.SymbolName) % nbucket;
            if (buckets[bucket] == 0)
            {
                buckets[bucket] = symIndex;
                continue;
            }

            uint cursor = buckets[bucket];
            while (chains[cursor] != 0)
            {
                cursor = chains[cursor];
            }

            chains[cursor] = symIndex;
        }

        var bytes = new byte[(2 + buckets.Length + chains.Length) * 4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0, 4), nbucket);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), nchain);
        int offset = 8;
        foreach (uint bucket in buckets)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), bucket);
            offset += 4;
        }

        foreach (uint chain in chains)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), chain);
            offset += 4;
        }

        return bytes;
    }

    private static uint ElfHash(string value)
    {
        uint hash = 0;
        foreach (byte b in Encoding.ASCII.GetBytes(value))
        {
            hash = (hash << 4) + b;
            uint x = hash & 0xF0000000;
            if (x != 0)
            {
                hash ^= x >> 24;
            }

            hash &= ~x;
        }

        return hash;
    }

    private static void AlignImportStream(MemoryStream stream, int alignment)
    {
        while ((stream.Position % alignment) != 0)
        {
            stream.WriteByte(0);
        }
    }

    private static string ReadElfString(byte[] table, uint offset)
    {
        int start = checked((int)offset);
        int end = start;
        while (end < table.Length && table[end] != 0)
        {
            end++;
        }

        return Encoding.ASCII.GetString(table, start, end - start);
    }

    private static LaidOutElfSections LayoutElfAllocatedSections(
        IReadOnlyList<ElfAllocatedSection> sections,
        ulong dataVa)
    {
        if (sections.Count == 0)
        {
            return new LaidOutElfSections([], new Dictionary<int, ulong>());
        }

        using var stream = new MemoryStream();
        var sectionBaseVas = new Dictionary<int, ulong>();
        foreach (ElfAllocatedSection section in sections)
        {
            int alignment = checked((int)Math.Max(1, Math.Min(section.Alignment, (ulong)int.MaxValue)));
            int alignedOffset = Align(checked((int)stream.Position), alignment);
            while (stream.Position < alignedOffset)
            {
                stream.WriteByte(0);
            }

            sectionBaseVas[section.SectionIndex] = dataVa + (ulong)stream.Position;
            stream.Write(section.Bytes);
        }

        return new LaidOutElfSections(stream.ToArray(), sectionBaseVas);
    }

    private static (byte[] Bytes, Dictionary<string, int> NameOffsets) BuildSectionNameStringTable(
        bool hasData, IReadOnlyList<ElfDebugSection> debugSections)
    {
        var shstrtab = new MemoryStream();
        var nameOffsets = new Dictionary<string, int>(StringComparer.Ordinal);

        shstrtab.WriteByte(0); // null name at offset 0

        nameOffsets[".text"] = (int)shstrtab.Position;
        shstrtab.Write(Encoding.ASCII.GetBytes(".text\0"));

        if (hasData)
        {
            nameOffsets[".data"] = (int)shstrtab.Position;
            shstrtab.Write(Encoding.ASCII.GetBytes(".data\0"));
        }

        foreach (var debugSection in debugSections)
        {
            nameOffsets[debugSection.Name] = (int)shstrtab.Position;
            shstrtab.Write(Encoding.ASCII.GetBytes(debugSection.Name + "\0"));
        }

        nameOffsets[".shstrtab"] = (int)shstrtab.Position;
        shstrtab.Write(Encoding.ASCII.GetBytes(".shstrtab\0"));

        return (shstrtab.ToArray(), nameOffsets);
    }

    private static byte[] BuildLinuxTrampoline(int entryOffsetInText)
    {
        var bytes = new byte[LinuxTrampolineLength];
        int index = 0;
        bytes[index++] = 0x48;
        bytes[index++] = 0x89;
        bytes[index++] = 0xE7;
        bytes[index++] = 0xE8;
        int relativeCall = checked(LinuxTrampolineLength + entryOffsetInText - 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(index, 4), relativeCall);
        index += 4;
        bytes[index++] = 0xBF;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(index, 4), 0);
        index += 4;
        bytes[index++] = 0xB8;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(index, 4), 60);
        index += 4;
        bytes[index++] = 0x0F;
        bytes[index] = 0x05;
        return bytes;
    }

    private readonly record struct ParsedElfObject(
        byte[] TextBytes,
        int EntryOffsetInText,
        List<ElfSectionHeader> RelocationSections,
        ElfSectionHeader SymbolTable,
        int TextSectionIndex,
        List<ElfAllocatedSection> AllocatedSections,
        List<ElfTlsSection> TlsSections,
        List<ElfDebugSection> DebugSections,
        List<ElfSectionHeader> DebugRelocationSections,
        List<ElfSectionHeader> AllocatedRelocationSections);

    private readonly record struct ElfSectionHeader(
        uint NameOffset,
        uint Type,
        ulong Flags,
        ulong Offset,
        ulong Size,
        uint Link,
        uint Info,
        ulong AddressAlign,
        ulong EntrySize);

    private readonly record struct ElfSymbol(
        uint NameIndex,
        ushort SectionIndex,
        ulong Value);

    private readonly record struct ElfAllocatedSection(
        int SectionIndex,
        byte[] Bytes,
        ulong Alignment);

    // A thread-local section (.tdata/.tbss). InitBytes is the file image (empty for NOBITS .tbss);
    // Size is its memory footprint. These form the PT_TLS template, addressed via TPREL, not a VA.
    private readonly record struct ElfTlsSection(
        int SectionIndex,
        byte[] InitBytes,
        ulong Size,
        ulong Alignment);

    private readonly record struct LaidOutElfSections(
        byte[] DataBytes,
        Dictionary<int, ulong> SectionBaseVas);

    private readonly record struct ElfDebugSection(
        string Name,
        int SectionIndex,
        byte[] Bytes,
        ulong Alignment);

    private readonly record struct LinuxDynamicImport(
        string SymbolName,
        string LibraryName,
        int SymbolIndex);

    private readonly record struct LinuxDynamicImportLayout(
        byte[] StubBytes,
        byte[] Bytes,
        IReadOnlyDictionary<string, ulong> ImportStubVas,
        uint InterpDataOffset,
        uint InterpByteCount,
        uint DynamicDataOffset,
        uint DynamicByteCount)
    {
        internal static LinuxDynamicImportLayout Empty => new(
            StubBytes: [],
            Bytes: [],
            ImportStubVas: new Dictionary<string, ulong>(StringComparer.Ordinal),
            InterpDataOffset: 0,
            InterpByteCount: 0,
            DynamicDataOffset: 0,
            DynamicByteCount: 0);
    }

    private readonly record struct LinkerDataSegment(int Offset, byte[] Bytes);
}
