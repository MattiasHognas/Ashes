// usage: rcmark <dump> <roots-dir> [base-hex]
// rcwalk with a reachability column: prints one line per live RC cell,
// "<header-addr> <total-size> <shape> <site-hex> <R|U>", where R means some root word reaches the
// cell, directly or through the payload words of other reached cells, and U means nothing does.
// The roots come from the files exitdump.sh writes into <roots-dir>, scanned as aligned 8-byte
// words: "registers.txt", whose every 0x token is a word, and of the "*.bin" files (the program's
// writable memory outside the reference-counted range) the live roots only: each stack from its
// thread's stack pointer up (RCMARK_RED_ZONE=<bytes> keeps that many below it, for a thread
// stopped in a leaf function; the exit_group caller is the entry function or a function that
// calls, so 0 by default), the executable's own data, and each arena below its cursor (see
// scanLiveRoots). RCMARK_ROOTS=all marks from every dumped byte above a stack pointer instead, as
// this tool did before it knew the cursors: dead arena space, the libc heap and other libraries'
// data then count as roots and hide leaks as reachable. A dump without ranges.txt or arenas.txt is
// marked that way too, with a warning; RCMARK_ROOTS=live refuses it.
// A word reaches a cell when, with its top 16 bits cleared, it equals the cell's payload address or
// its RC header address.
// The mark is conservative: a stale word in a live root (a stack slot the frame no longer reads)
// also reaches a cell, and payload words are scanned whatever their type. So U is a sure leak and
// R an upper bound on what the program still held at exit. Pointers into the middle of a payload
// are not followed. The last lines on standard error give the headline: cells live at exit, cells
// reachable from the roots, and the difference, which leaked.
#define _GNU_SOURCE
#include <dirent.h>
#include <fcntl.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <unistd.h>

// A released block keeps its RC header: the release writes only the free-list link (the next
// free block, or 0 at the list's end) over the prefix's second word. In a program built with
// ASHES_RC_SITES=1 that word is the allocation site, a code address, in every block in use, so a
// block whose word is 0 or a region address is free. sitesBuild says whether the dump is of such
// a program: some block among the first million carries a code address.
static int sitesBuild = -1;
static int detectSites(const uint8_t *d, uint64_t len, uint64_t base) {
    uint64_t o = 0, seen = 0;
    while (o + 32 <= len && seen < 1000000) {
        const uint64_t *w = (const uint64_t *)(d + o);
        uint64_t bytes = w[0];
        if (bytes < 32 || (bytes & 15) != 0) { o += 16; continue; }
        if (w[1] != 0 && w[1] < base) return 1;
        seen++; o += bytes;
    }
    return 0;
}
static int releasedBlock(uint64_t site, uint64_t base) {
    return sitesBuild == 1 && (site == 0 || (site >= base && site < base + 0x40000000000ULL));
}

static const uint8_t *d;
// A sparse dump (exitdump.sh all) is mostly holes: a zero prefix at a page boundary steps to the
// file's next data, which the file system reports page-aligned, so the walk stays in step.
static int dumpFd;
static uint64_t pastZero(uint64_t o, uint64_t len) {
    if ((o & 4095) == 0) { off_t n = lseek(dumpFd, (off_t)o, SEEK_DATA); if (n < 0) return len; if ((uint64_t)n > o) return (uint64_t)n & ~15ULL; }
    return o + 16;
}
static uint64_t len, base, slots;
static uint8_t *live, *marked, *inner;
static uint64_t *stack, depth, capacity, rootWords, rootBytes, directMarks;

static int bit(const uint8_t *map, uint64_t i) { return (map[i >> 3] >> (i & 7)) & 1; }
static void set(uint8_t *map, uint64_t i) { map[i >> 3] |= (uint8_t)(1 << (i & 7)); }

// The slot of a payload address: one per 16 bytes of the dump.
static const char *rootName; static uint64_t rootOffset; static int verbose;
static void reach(uint64_t word, int fromRoot) {
    uint64_t w = word & 0xffffffffffffULL;
    if (w < base + 32 || w >= base + len || (w & 15) != 0) return;
    uint64_t i = (w - base) / 16;
    if (!bit(live, i)) { if (i + 1 < slots && bit(live, i + 1)) i++; else return; }
    if (bit(marked, i)) return;
    set(marked, i);
    if (fromRoot) { directMarks++; if (verbose) fprintf(stderr, "rcmark: root %s+%llx reaches %llx\n", rootName, (unsigned long long)rootOffset, (unsigned long long)(base + i * 16)); }
    if (depth == capacity) { capacity = capacity ? capacity * 2 : 1 << 20; stack = realloc(stack, capacity * 8); if (!stack) { perror("rcmark: stack"); exit(1); } }
    stack[depth++] = i;
}

static void drain(void) {
    while (depth > 0) {
        uint64_t i = stack[--depth];
        const uint64_t *header = (const uint64_t *)(d + i * 16 - 16);
        uint64_t size = header[1];
        if (i * 16 + size > len) size = len - i * 16;
        const uint64_t *payload = header + 2;
        for (uint64_t k = 0; k < size / 8; k++) reach(payload[k], 0);
    }
}

static int plausible(const uint64_t *w, uint64_t o, uint64_t *bytesOut) {
    uint64_t bytes = w[0];
    *bytesOut = bytes;
    if (bytes == 0) return 0;
    if (bytes < 32 || (bytes & 15) != 0 || o + bytes > len + 4096) return -1;
    uint64_t count = w[2], size = w[3];
    if (releasedBlock(w[1], base)) return 3;
    int liveCount = (count >= 1 && count < (1ULL << 32)) || count == (1ULL << 62);
    return liveCount && size <= bytes - 32 && size + 15 >= bytes - 32 ? 1 : 2;
}

static uint64_t sps[4096], redZone; static int nsps; static uint64_t deadStackBytes;

// Registers first: every 0x token is a root word, and each thread's stack pointer ("rsp" on x64,
// "sp" on arm64) bounds its stack, whose words below it (less the red zone) are dead.
static void scanRegisters(const char *dir) {
    char path[8192], token[256], previous[256] = "";
    snprintf(path, sizeof path, "%s/registers.txt", dir);
    FILE *f = fopen(path, "r");
    if (!f) return;
    rootName = "registers"; rootOffset = 0;
    while (fscanf(f, "%255s", token) == 1) {
        if (token[0] == '0' && token[1] == 'x') {
            uint64_t v = strtoull(token, 0, 16);
            if ((strcmp(previous, "rsp") == 0 || strcmp(previous, "sp") == 0) && nsps < 4096) sps[nsps++] = v;
            reach(v, 1); rootWords++;
        }
        snprintf(previous, sizeof previous, "%s", token);
    }
    fclose(f);
    drain();
}

static void scanRoots(const char *dir) {
    scanRegisters(dir);
    DIR *dp = opendir(dir);
    if (!dp) { perror("rcmark: roots"); exit(1); }
    struct dirent *e;
    char path[8192];
    while ((e = readdir(dp))) {
        size_t n = strlen(e->d_name);
        if (n <= 4 || strcmp(e->d_name + n - 4, ".bin") != 0) continue;
        snprintf(path, sizeof path, "%s/%s", dir, e->d_name);
        int fd = open(path, O_RDONLY);
        struct stat st;
        if (fd < 0 || fstat(fd, &st) != 0 || st.st_size < 8) { if (fd >= 0) close(fd); continue; }
        const uint64_t *w = mmap(0, (size_t)st.st_size, PROT_READ, MAP_PRIVATE, fd, 0);
        if (w == MAP_FAILED) { perror("rcmark: mmap root"); exit(1); }
        uint64_t start = strtoull(e->d_name, 0, 16), end = start + (uint64_t)st.st_size, first = 0;
        for (int s = 0; s < nsps; s++)
            if (sps[s] > start && sps[s] <= end) { uint64_t live = sps[s] - redZone > start ? sps[s] - redZone : start; first = (live - start) / 8; }
        deadStackBytes += first * 8;
        rootName = e->d_name;
        for (uint64_t k = first; k < (uint64_t)st.st_size / 8; k++) { rootOffset = k * 8; reach(w[k], 1); if (depth > (1 << 20)) drain(); }
        rootWords += (uint64_t)st.st_size / 8 - first; rootBytes += (uint64_t)st.st_size;
        drain();
        munmap((void *)w, (size_t)st.st_size); close(fd);
    }
    closedir(dp);
}

// The live roots: of the dumped memory, only what the program could still read a value from when
// it stopped. That is each thread's stack from its stack pointer up, the executable's own data,
// and every arena (the scoped arena, the to-space, the blob region) below its cursor: the chunk
// the cursor is in from its base to the cursor, and the chunks linked before it whole. A chunk
// starts with the end of the chunk before it (0 for the first) and its end word holds its base.
// Everything else exitdump.sh dumped is left out: an arena above its cursor (bump space a scope
// gave back, still full of the pointers it held), the libc heap and every other anonymous mapping
// (a shared library's data, a library's own mappings), none of which holds a value of the program.
// The mapping kinds come from <roots-dir>/ranges.txt and the arenas' cursor and end words from
// <roots-dir>/arenas.txt, both written by exitdump.sh.
typedef struct { uint64_t start, end; const uint64_t *words; } RootFile;
typedef struct { uint64_t start, end; const char *kind; } Span;
static RootFile rootFiles[8192]; static int nRootFiles;
static Span spans[65536]; static int nSpans;
static uint64_t liveBytes[4]; static const char *liveKinds[4] = { "stack", "exe", "arena", "" };

static int readWord(uint64_t address, uint64_t *value) {
    for (int f = 0; f < nRootFiles; f++)
        if (address >= rootFiles[f].start && address + 8 <= rootFiles[f].end) { *value = rootFiles[f].words[(address - rootFiles[f].start) / 8]; return 1; }
    return 0;
}

static void addSpan(uint64_t start, uint64_t end, int kind) {
    if (end <= start || nSpans == 65536) return;
    spans[nSpans++] = (Span){ start, end, liveKinds[kind] };
    liveBytes[kind] += end - start;
}

static void loadRootFiles(const char *dir) {
    DIR *dp = opendir(dir);
    if (!dp) { perror("rcmark: roots"); exit(1); }
    struct dirent *e;
    char path[8192];
    while ((e = readdir(dp)) && nRootFiles < 8192) {
        size_t n = strlen(e->d_name);
        if (n <= 4 || strcmp(e->d_name + n - 4, ".bin") != 0) continue;
        snprintf(path, sizeof path, "%s/%s", dir, e->d_name);
        int fd = open(path, O_RDONLY);
        struct stat st;
        if (fd < 0 || fstat(fd, &st) != 0 || st.st_size < 8) { if (fd >= 0) close(fd); continue; }
        const uint64_t *w = mmap(0, (size_t)st.st_size, PROT_READ, MAP_PRIVATE, fd, 0);
        if (w == MAP_FAILED) { perror("rcmark: mmap root"); exit(1); }
        uint64_t start = strtoull(e->d_name, 0, 16);
        rootFiles[nRootFiles++] = (RootFile){ start, start + (uint64_t)st.st_size, w };
        rootBytes += (uint64_t)st.st_size;
    }
    closedir(dp);
}

// Returns how many arenas it could follow, 0 when the dump carries none.
static int liveArenas(const char *dir) {
    char path[8192], how[64];
    snprintf(path, sizeof path, "%s/arenas.txt", dir);
    FILE *f = fopen(path, "r");
    if (!f) return 0;
    unsigned long long cursorSlot, endSlot; int followed = 0;
    while (fscanf(f, "%llx %llx %63s", &cursorSlot, &endSlot, how) == 3) {
        uint64_t cursor, end, chunk, previous;
        // A slot outside the dump belonged to a thread that has ended, and an arena whose end is 0
        // was never given a chunk.
        if (!readWord(cursorSlot, &cursor) || !readWord(endSlot, &end) || end == 0) continue;
        if (!readWord(end, &chunk) || chunk >= cursor || cursor > end + 8) {
            fprintf(stderr, "rcmark: the arena at %llx/%llx (%s) does not read as a chunk (cursor %llx, end %llx): left out\n", cursorSlot, endSlot, how, (unsigned long long)cursor, (unsigned long long)end);
            continue;
        }
        addSpan(chunk, cursor, 2); followed++;
        for (int guard = 0; guard < 1000000 && readWord(chunk, &previous) && previous != 0; guard++) {
            if (!readWord(previous, &chunk) || chunk >= previous) break;
            addSpan(chunk, previous + 8, 2);
        }
    }
    fclose(f);
    return followed;
}

// Returns 0 when the dump lacks what the live roots need.
static int scanLiveRoots(const char *dir) {
    char path[8192], kind[64];
    snprintf(path, sizeof path, "%s/ranges.txt", dir);
    FILE *f = fopen(path, "r");
    if (!f) return 0;
    loadRootFiles(dir);
    if (!liveArenas(dir)) { fclose(f); return 0; }
    scanRegisters(dir);
    unsigned long long start, end;
    while (fscanf(f, "%llx %llx %63s", &start, &end, kind) == 3) {
        if (strcmp(kind, "exe") == 0) addSpan(start, end, 1);
        for (int s = 0; s < nsps; s++)
            if (sps[s] >= start && sps[s] < end) addSpan(sps[s] - redZone > start ? sps[s] - redZone : start, end, 0);
    }
    fclose(f);
    for (int s = 0; s < nSpans; s++)
        for (int r = 0; r < nRootFiles; r++) {
            uint64_t from = spans[s].start > rootFiles[r].start ? spans[s].start : rootFiles[r].start;
            uint64_t to = spans[s].end < rootFiles[r].end ? spans[s].end : rootFiles[r].end;
            from = (from + 7) & ~7ULL;
            rootName = spans[s].kind;
            for (uint64_t a = from; a + 8 <= to; a += 8) { rootOffset = a; reach(rootFiles[r].words[(a - rootFiles[r].start) / 8], 1); rootWords++; if (depth > (1 << 20)) drain(); }
            drain();
        }
    return 1;
}

// Every unreachable cell another unreachable cell's payload names: what is left unflagged is
// the top of a leaked structure, the cell whose missing release leaked everything below it.
static void flagInner(void) {
    uint64_t o = 0, bytes;
    while (o + 32 <= len) {
        const uint64_t *w = (const uint64_t *)(d + o);
        int kind = plausible(w, o, &bytes);
        if (kind <= 0) { o = kind == 0 ? pastZero(o, len) : o + 16; continue; }
        if (kind == 1 && !bit(marked, (o + 32) / 16)) {
            uint64_t size = w[3];
            if (o + 32 + size > len) size = len - o - 32;
            for (uint64_t k = 0; k < size / 8; k++) {
                uint64_t t = w[4 + k] & 0xffffffffffffULL;
                if (t < base + 32 || t >= base + len || (t & 15) != 0) continue;
                uint64_t i = (t - base) / 16;
                if (!bit(live, i)) { if (i + 1 < slots && bit(live, i + 1)) i++; else continue; }
                if (i != (o + 32) / 16) set(inner, i);
            }
        }
        o += bytes;
    }
}

// RCMARK_HOLDERS=<file>: every unreachable cell is credited to the leak root whose structure holds
// it, the first one in address order that reaches it through other unreachable cells, and the file
// gets one line per (cell site, root site, root shape) triple, "<cells> <bytes> <cell-site-hex>
// <root-site-hex> <roots> <root-shape>": where a structure's cells were allocated beside where its
// missing release belongs, how many leak roots hold them, and what those roots are, keyed as
// by-shape keys a cell (its block size and its first payload word: a small number such as a tag, a
// pointer, or "big").

typedef struct { uint64_t cellSite, rootSite, rootShape, cells, bytes, roots; } Pair;
static Pair *pairs; static uint64_t pairCapacity, pairCount;
static uint8_t *owned;

static uint64_t pairHash(uint64_t cellSite, uint64_t rootSite, uint64_t rootShape) {
    return (cellSite * 0x9e3779b97f4a7c15ULL ^ rootSite ^ rootShape * 0xc2b2ae3d27d4eb4fULL) & (pairCapacity - 1);
}

static void creditPair(uint64_t cellSite, uint64_t rootSite, uint64_t rootShape, uint64_t bytes, int isRoot) {
    if (pairCount * 2 >= pairCapacity) {
        uint64_t oldCapacity = pairCapacity; Pair *old = pairs;
        pairCapacity = pairCapacity ? pairCapacity * 2 : 1 << 16;
        pairs = calloc(pairCapacity, sizeof(Pair));
        if (!pairs) { perror("rcmark: holders"); exit(1); }
        pairCount = 0;
        for (uint64_t k = 0; k < oldCapacity; k++) if (old[k].cells) {
            uint64_t h = pairHash(old[k].cellSite, old[k].rootSite, old[k].rootShape);
            while (pairs[h].cells) h = (h + 1) & (pairCapacity - 1);
            pairs[h] = old[k]; pairCount++;
        }
        free(old);
    }
    uint64_t h = pairHash(cellSite, rootSite, rootShape);
    while (pairs[h].cells && (pairs[h].cellSite != cellSite || pairs[h].rootSite != rootSite || pairs[h].rootShape != rootShape)) h = (h + 1) & (pairCapacity - 1);
    if (!pairs[h].cells) { pairs[h].cellSite = cellSite; pairs[h].rootSite = rootSite; pairs[h].rootShape = rootShape; pairCount++; }
    pairs[h].cells++; pairs[h].bytes += bytes; pairs[h].roots += isRoot;
}

static uint64_t siteOf(uint64_t i) { return *(const uint64_t *)(d + i * 16 - 24); }

// A root's shape as by-shape keys a cell: its block size (payload plus header) in the high bits and
// its first payload word below, a small number as it is, a pointer into the region as ptrShape, and
// anything else as bigShape.
static const uint64_t ptrShape = 0xfffff, bigShape = 0xffffe;
static uint64_t shapeOf(uint64_t i) {
    const uint64_t *header = (const uint64_t *)(d + i * 16 - 16);
    uint64_t size = header[1], first = size >= 8 ? header[2] : 0;
    uint64_t code = first >= base && first < base + 0x40000000000ULL ? ptrShape : first < 100000 ? first : bigShape;
    return ((size + 16) << 20) | code;
}

static void printShape(FILE *f, uint64_t shape) {
    uint64_t code = shape & 0xfffff;
    if (code == ptrShape) fprintf(f, "%llu_ptr", (unsigned long long)(shape >> 20));
    else if (code == bigShape) fprintf(f, "%llu_big", (unsigned long long)(shape >> 20));
    else fprintf(f, "%llu_%llu", (unsigned long long)(shape >> 20), (unsigned long long)code);
}

static void ownFrom(uint64_t rootIndex) {
    uint64_t rootSite = siteOf(rootIndex), rootShape = shapeOf(rootIndex);
    depth = 0;
    set(owned, rootIndex);
    stack[depth++] = rootIndex;
    while (depth > 0) {
        uint64_t i = stack[--depth];
        const uint64_t *header = (const uint64_t *)(d + i * 16 - 16);
        uint64_t size = header[1];
        if (i * 16 + size > len) size = len - i * 16;
        creditPair(siteOf(i), rootSite, rootShape, size + 16, i == rootIndex);
        const uint64_t *payload = header + 2;
        for (uint64_t k = 0; k < size / 8; k++) {
            uint64_t t = payload[k] & 0xffffffffffffULL;
            if (t < base + 32 || t >= base + len || (t & 15) != 0) continue;
            uint64_t j = (t - base) / 16;
            if (!bit(live, j)) { if (j + 1 < slots && bit(live, j + 1)) j++; else continue; }
            if (bit(marked, j) || bit(owned, j)) continue;
            set(owned, j);
            if (depth == capacity) { capacity = capacity ? capacity * 2 : 1 << 20; stack = realloc(stack, capacity * 8); if (!stack) { perror("rcmark: stack"); exit(1); } }
            stack[depth++] = j;
        }
    }
}

static void writeHolders(const char *path) {
    owned = calloc(slots / 8 + 1, 1);
    if (!owned) { perror("rcmark: holders"); exit(1); }
    if (capacity == 0) { capacity = 1 << 20; stack = malloc(capacity * 8); if (!stack) { perror("rcmark: stack"); exit(1); } }
    uint64_t o = 0, bytes;
    while (o + 32 <= len) {
        const uint64_t *w = (const uint64_t *)(d + o);
        int kind = plausible(w, o, &bytes);
        if (kind <= 0) { o = kind == 0 ? pastZero(o, len) : o + 16; continue; }
        uint64_t i = (o + 32) / 16;
        if (kind == 1 && !bit(marked, i) && !bit(inner, i) && !bit(owned, i)) ownFrom(i);
        o += bytes;
    }
    FILE *f = fopen(path, "w");
    if (!f) { perror("rcmark: holders file"); exit(1); }
    for (uint64_t k = 0; k < pairCapacity; k++) if (pairs[k].cells) {
        fprintf(f, "%llu %llu %llx %llx %llu ", (unsigned long long)pairs[k].cells, (unsigned long long)pairs[k].bytes, (unsigned long long)pairs[k].cellSite, (unsigned long long)pairs[k].rootSite, (unsigned long long)pairs[k].roots);
        printShape(f, pairs[k].rootShape);
        fputc(10, f);
    }
    fclose(f);
}

int main(int argc, char **argv) {
    if (argc < 3) { fprintf(stderr, "usage: rcmark <dump> <roots-dir> [base-hex]\n"); return 2; }
    base = argc > 3 ? strtoull(argv[3], 0, 16) : 0x100000000000ULL;
    verbose = getenv("RCMARK_VERBOSE") != 0;
    redZone = getenv("RCMARK_RED_ZONE") ? strtoull(getenv("RCMARK_RED_ZONE"), 0, 10) & ~7ULL : 0;
    int fd = open(argv[1], O_RDONLY);
    if (fd < 0) { perror("open"); return 1; }
    dumpFd = fd;
    struct stat st; fstat(fd, &st);
    len = (uint64_t)st.st_size;
    d = mmap(0, len, PROT_READ, MAP_PRIVATE, fd, 0);
    if (d == MAP_FAILED) { perror("mmap"); return 1; }
    slots = len / 16 + 1;
    live = calloc(slots / 8 + 1, 1); marked = calloc(slots / 8 + 1, 1); inner = calloc(slots / 8 + 1, 1);
    if (!live || !marked || !inner) { perror("rcmark: bitmaps"); return 1; }
    sitesBuild = detectSites(d, len, base);
    uint64_t o = 0, bytes, cells = 0, released = 0;
    while (o + 32 <= len) {
        int kind = plausible((const uint64_t *)(d + o), o, &bytes);
        if (kind <= 0) { o = kind == 0 ? pastZero(o, len) : o + 16; continue; }
        if (kind == 1) { set(live, (o + 32) / 16); cells++; }
        if (kind == 3) released++;
        o += bytes;
    }
    const char *wanted = getenv("RCMARK_ROOTS");
    int liveRoots = !(wanted && strcmp(wanted, "all") == 0);
    if (liveRoots && !scanLiveRoots(argv[2])) {
        if (wanted && strcmp(wanted, "live") == 0) {
            fprintf(stderr, "rcmark: %s has no ranges.txt or no arena in arenas.txt (a dump taken before exitdump.sh read the arena cursors, or one it could not read them in): the live roots are unknown\n", argv[2]);
            return 1;
        }
        fprintf(stderr, "rcmark: WARNING: %s has no ranges.txt or no arena in arenas.txt, so the mark is from ALL dumped memory; dead arena space and other libraries' data hide leaks as reachable\n", argv[2]);
        liveRoots = 0; rootBytes = 0; rootWords = 0; directMarks = 0; nsps = 0;
    }
    if (!liveRoots) scanRoots(argv[2]);
    flagInner();
    if (getenv("RCMARK_HOLDERS")) writeHolders(getenv("RCMARK_HOLDERS"));
    uint64_t reached = 0, reachedBytes = 0, lostBytes = 0, leakRoots = 0;
    uint64_t beyondWords = 0, beyondCells = 0;
    o = 0;
    while (o + 32 <= len) {
        const uint64_t *w = (const uint64_t *)(d + o);
        int kind = plausible(w, o, &bytes);
        if (kind <= 0) { o = kind == 0 ? pastZero(o, len) : o + 16; continue; }
        if (kind == 1) {
            uint64_t size = w[3], first = size >= 8 ? w[4] : 0, i = (o + 32) / 16;
            char shape[32];
            if (first >= base && first < base + 0x40000000000ULL) snprintf(shape, sizeof shape, "ptr");
            else if (first < 100000) snprintf(shape, sizeof shape, "%llu", (unsigned long long)first);
            else snprintf(shape, sizeof shape, "big");
            // A payload word naming a region address above the dump: a cell the dump does not hold.
            uint64_t beyond = 0;
            for (uint64_t k = 0; k < size / 8 && o + 32 + k * 8 + 8 <= len; k++) if (w[4 + k] >= base + len && w[4 + k] < base + 0x40000000000ULL && (w[4 + k] & 15) == 0) beyond++;
            if (beyond) { beyondWords += beyond; beyondCells++; }
            int r = bit(marked, i);
            char reach = r ? 'R' : bit(inner, i) ? 'U' : 'L';
            if (r) { reached++; reachedBytes += size + 16; } else { lostBytes += size + 16; if (reach == 'L') leakRoots++; }
            printf("%llx %llu %s %llx %c\n", (unsigned long long)(base + o + 16), (unsigned long long)(size + 16), shape, (unsigned long long)w[1], reach);
        }
        o += bytes;
    }
    fprintf(stderr, "rcmark: %llu live cells, %llu reachable (%llu bytes), %llu unreachable (%llu bytes) of which %llu leak roots; %llu root bytes (%llu of them dead stack below a stack pointer, skipped), %llu root words, %llu cells reached directly from a root\n",
        (unsigned long long)cells, (unsigned long long)reached, (unsigned long long)reachedBytes, (unsigned long long)(cells - reached), (unsigned long long)lostBytes, (unsigned long long)leakRoots,
        (unsigned long long)rootBytes, (unsigned long long)deadStackBytes, (unsigned long long)rootWords, (unsigned long long)directMarks);
    fprintf(stderr, "rcmark: %s; %llu released blocks skipped\n", sitesBuild ? "allocation sites recorded" : "no allocation sites, released blocks cannot be told from live ones", (unsigned long long)released);
    // extent.txt beside the dump (exitdump.sh) says how far the region was committed: a dump that
    // reaches it holds every cell, and such words are then data that only looks like an address.
    uint64_t committed = 0; char extentPath[8192]; const char *slash = strrchr(argv[1], 47);
    snprintf(extentPath, sizeof extentPath, "%.*s/extent.txt", slash ? (int)(slash - argv[1]) : 1, slash ? argv[1] : ".");
    FILE *extent = fopen(extentPath, "r"); unsigned long long extentBytes = 0;
    if (extent) { if (fscanf(extent, "%llu", &extentBytes) == 1) committed = extentBytes; fclose(extent); }
    if (committed > len)
        fprintf(stderr, "rcmark: WARNING: the region is committed up to %llu bytes and the dump holds %llu: the cells above the dump are not counted (dump it whole, exitdump.sh all)\n", (unsigned long long)committed, (unsigned long long)len);
    if (beyondWords && committed == 0)
        fprintf(stderr, "rcmark: WARNING: %llu payload words of %llu live cells name region addresses above the dump's %llu bytes; if they are many, the region goes on past the dump and the cells there are not counted (dump it whole, exitdump.sh all)\n",
            (unsigned long long)beyondWords, (unsigned long long)beyondCells, (unsigned long long)len);
    if (liveRoots) {
        fprintf(stderr, "rcmark: roots live: registers, %llu bytes of stack above a stack pointer, %llu bytes of the executable's data, %llu bytes of arena below a cursor; the other %llu dumped bytes are not roots\n",
            (unsigned long long)liveBytes[0], (unsigned long long)liveBytes[1], (unsigned long long)liveBytes[2], (unsigned long long)(rootBytes > liveBytes[0] + liveBytes[1] + liveBytes[2] ? rootBytes - liveBytes[0] - liveBytes[1] - liveBytes[2] : 0));
        fprintf(stderr, "rcmark: HEADLINE %llu cells live at exit, %llu reachable from the live roots, %llu leaked (%llu bytes)\n",
            (unsigned long long)cells, (unsigned long long)reached, (unsigned long long)(cells - reached), (unsigned long long)lostBytes);
        fprintf(stderr, "rcmark: a leaked cell is a sure leak; a reachable one is at most held, since the mark is conservative\n");
    } else {
        fprintf(stderr, "rcmark: roots all: every dumped byte above a stack pointer, dead arena space and other libraries' data included\n");
        fprintf(stderr, "rcmark: HEADLINE %llu cells live at exit, %llu reachable from all dumped memory, at least %llu leaked (%llu bytes); RCMARK_ROOTS=live counts from the live roots\n",
            (unsigned long long)cells, (unsigned long long)reached, (unsigned long long)(cells - reached), (unsigned long long)lostBytes);
    }
    return 0;
}
