// usage: rootranges <pid> <out-dir> [region]
// Run from gdb while the program is stopped: writes the gdb commands that dump the program's root
// memory into <out-dir>/roots, one file per resident run "<start-hex>-<end-hex>.bin". The roots
// are every writable private mapping that is anonymous (the stacks, the arena, the libc heap) or
// belongs to the program's own executable (its .data and .bss); the reference-counted range
// (0x100000000000 to 0x140000000000), read-only mappings and other files' mappings are skipped.
// Only resident or swapped pages are dumped (from /proc/<pid>/pagemap), so a large reservation
// that was barely touched costs only its touched pages; a run is split at 1 GiB. Prints the total
// root bytes to stderr. Also writes <out-dir>/roots/ranges.txt, one line per mapping it dumped from,
// "<start-hex> <end-hex> <kind>", kind being exe (the executable's own data), stack, heap (the libc
// heap) or anon (any other anonymous mapping: an arena chunk, a thread stack, a library's zeroed
// data, a libc mmap), which is how rcmark tells live roots from the rest.
//
// The reference-counted range itself is measured: <out-dir>/extent.txt gets one line,
// "<committed-bytes-from-the-base> <resident-bytes> <mappings>", the first being where the last
// writable mapping of the range ends. The runtime never hands an address of the range out twice,
// and every block above 4096 bytes takes a 64 KiB stretch of its own, so a long run commits far
// more address space than it keeps resident: the cells live at its end sit wherever the heap had
// got to when they were allocated, tens of GiB above the base after a few minutes. With "region"
// the commands also dump every resident run of the range into <out-dir>/region.bin at its offset
// from the base (a sparse file as long as the committed range), so the dump holds every cell
// whatever the range's extent.
#include <fcntl.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

static const uint64_t rcStart = 0x100000000000ULL, rcEnd = 0x140000000000ULL, page = 4096, piece = 1ULL << 30;
static uint64_t total = 0, regionResident = 0, regionEnd = 0, regionMappings = 0;
static int pagemap, region;

static void emit(const char *out, uint64_t start, uint64_t end, int inRegion) {
    for (uint64_t s = start; s < end; s += piece) {
        uint64_t e = end - s > piece ? s + piece : end;
        if (!inRegion) {
            printf("dump binary memory %s/roots/%llx-%llx.bin %llu %llu\n", out, (unsigned long long)s, (unsigned long long)e, (unsigned long long)s, (unsigned long long)e);
            total += e - s;
            continue;
        }
        regionResident += e - s;
        if (!region) continue;
        printf("dump binary memory %s/chunk.bin %llu %llu\n", out, (unsigned long long)s, (unsigned long long)e);
        printf("shell dd if=%s/chunk.bin of=%s/region.bin bs=4096 seek=%llu conv=notrunc status=none && rm %s/chunk.bin\n", out, out, (unsigned long long)((s - rcStart) / page), out);
    }
}

// The resident or swapped runs of one mapping.
static void runs(const char *out, uint64_t start, uint64_t end, int inRegion) {
    uint64_t runStart = 0; int inRun = 0;
    static uint64_t entries[4096]; uint64_t batchStart = 0, batchCount = 0;
    for (uint64_t a = start; a < end; a += page) {
        if (a >= batchStart + batchCount * page) {
            uint64_t want = (end - a) / page < 4096 ? (end - a) / page : 4096;
            ssize_t got = pread(pagemap, entries, want * 8, (off_t)(a / page * 8));
            batchStart = a; batchCount = got > 0 ? (uint64_t)got / 8 : 0;
            if (batchCount == 0) { entries[0] = 1ULL << 63; batchCount = 1; }
        }
        uint64_t entry = entries[(a - batchStart) / page];
        int present = (entry >> 62) != 0;
        if (present && !inRun) { runStart = a; inRun = 1; }
        if (!present && inRun) { emit(out, runStart, a, inRegion); inRun = 0; }
    }
    if (inRun) emit(out, runStart, end, inRegion);
}

int main(int argc, char **argv) {
    if (argc < 3) { fprintf(stderr, "usage: rootranges <pid> <out-dir> [region]\n"); return 2; }
    region = argc > 3 && strcmp(argv[3], "region") == 0;
    char path[256], exe[4096];
    snprintf(path, sizeof path, "/proc/%s/exe", argv[1]);
    ssize_t n = readlink(path, exe, sizeof exe - 1);
    exe[n > 0 ? n : 0] = 0;
    snprintf(path, sizeof path, "/proc/%s/maps", argv[1]);
    FILE *maps = fopen(path, "r");
    snprintf(path, sizeof path, "/proc/%s/pagemap", argv[1]);
    pagemap = open(path, O_RDONLY);
    if (!maps || pagemap < 0) { perror("rootranges: /proc"); return 1; }
    snprintf(path, sizeof path, "%s/roots/ranges.txt", argv[2]);
    FILE *ranges = fopen(path, "w");
    if (!ranges) { perror("rootranges: ranges.txt"); return 1; }
    char line[8192];
    while (fgets(line, sizeof line, maps)) {
        unsigned long long start, end, offset, inode; char perms[8], dev[16], file[4096] = "";
        if (sscanf(line, "%llx-%llx %7s %llx %15s %llu %4095[^\n]", &start, &end, perms, &offset, dev, &inode, file) < 6) continue;
        char *f = file; while (*f == ' ') f++;
        if (perms[0] != 'r' || perms[1] != 'w' || perms[3] != 'p') continue;
        if (start < rcEnd && end > rcStart) {
            if (start < rcStart || end > rcEnd) continue;
            regionMappings++;
            if (end - rcStart > regionEnd) regionEnd = end - rcStart;
            runs(argv[2], start, end, 1);
            continue;
        }
        if (inode != 0 && strcmp(f, exe) != 0) continue;
        fprintf(ranges, "%llx %llx %s\n", start, end, inode != 0 ? "exe" : strcmp(f, "[stack]") == 0 ? "stack" : strcmp(f, "[heap]") == 0 ? "heap" : "anon");
        runs(argv[2], start, end, 0);
    }
    fclose(ranges);
    if (region && regionEnd > 0) printf("shell truncate -s %llu %s/region.bin\n", (unsigned long long)regionEnd, argv[2]);
    snprintf(path, sizeof path, "%s/extent.txt", argv[2]);
    FILE *extent = fopen(path, "w");
    if (extent) { fprintf(extent, "%llu %llu %llu\n", (unsigned long long)regionEnd, (unsigned long long)regionResident, (unsigned long long)regionMappings); fclose(extent); }
    fprintf(stderr, "rootranges: %llu root bytes\n", (unsigned long long)total);
    fprintf(stderr, "rootranges: the reference-counted range is committed up to %llu bytes from its base (%.1f GiB) in %llu mappings, %llu bytes of it resident\n",
        (unsigned long long)regionEnd, (double)regionEnd / (double)(1ULL << 30), (unsigned long long)regionMappings, (unsigned long long)regionResident);
    return 0;
}
