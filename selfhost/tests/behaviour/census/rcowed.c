// usage: rcowed <dump> <cells> [base-hex]
// The references no cell accounts for. <cells> is rcmark's output for the same dump. For every
// cell the roots do not reach, counts the payload words of all live cells that name it; a cell
// whose reference count is above that number is held by something that is not a cell, and since no
// root reaches it, by nothing at all: each reference in excess was dropped without a release.
// Prints one line per such cell, "<header-addr> <total-size> <shape> <site-hex> L <references>",
// rcmark's line with the excess appended, so rcsites names it.
// A payload word is counted whatever its type, and a leaked cell whose fields were moved out still
// names whatever was allocated at those addresses since. Such stale words only ever raise the
// number of references seen, so they hide a missing release and never invent one: the list is a
// floor. Standard error says how many cells are named by more words than their count, the measure
// of how much the floor may be off.
#include <fcntl.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <unistd.h>

static const uint8_t *d; static uint64_t len, base, slots;
static uint8_t *live, *reached;
static int bit(const uint8_t *map, uint64_t i) { return (map[i >> 3] >> (i & 7)) & 1; }
static void set(uint8_t *map, uint64_t i) { map[i >> 3] |= (uint8_t)(1 << (i & 7)); }

int main(int argc, char **argv) {
    if (argc < 3) { fprintf(stderr, "usage: rcowed <dump> <cells> [base-hex]\n"); return 2; }
    base = argc > 3 ? strtoull(argv[3], 0, 16) : 0x100000000000ULL;
    int fd = open(argv[1], O_RDONLY);
    if (fd < 0) { perror("open"); return 1; }
    struct stat st; fstat(fd, &st);
    len = (uint64_t)st.st_size;
    d = mmap(0, len, PROT_READ, MAP_PRIVATE, fd, 0);
    if (d == MAP_FAILED) { perror("mmap"); return 1; }
    slots = len / 16 + 1;
    live = calloc(slots / 8 + 1, 1); reached = calloc(slots / 8 + 1, 1);
    uint32_t *named = calloc(slots, sizeof(uint32_t));
    if (!live || !reached || !named) { perror("rcowed: tables"); return 1; }
    FILE *cells = fopen(argv[2], "r");
    if (!cells) { perror("rcowed: cells"); return 1; }
    unsigned long long address, size, site; char shape[64], reach[4];
    while (fscanf(cells, "%llx %llu %63s %llx %3s", &address, &size, shape, &site, reach) == 5) {
        uint64_t i = (address + 16 - base) / 16;
        if (i >= slots) continue;
        set(live, i);
        if (reach[0] == 'R') set(reached, i);
    }
    for (uint64_t i = 2; i < slots; i++) {
        if (!bit(live, i)) continue;
        const uint64_t *header = (const uint64_t *)(d + i * 16 - 16);
        uint64_t bytes = header[1];
        if (i * 16 + bytes > len) bytes = len - i * 16;
        for (uint64_t k = 0; k < bytes / 8; k++) {
            uint64_t w = header[2 + k] & 0xffffffffffffULL;
            if (w < base + 32 || w >= base + len || (w & 15) != 0) continue;
            uint64_t j = (w - base) / 16;
            if (!bit(live, j)) { if (j + 1 < slots && bit(live, j + 1)) j++; else continue; }
            named[j]++;
        }
    }
    uint64_t owed = 0, references = 0, over = 0, leaked = 0;
    rewind(cells);
    while (fscanf(cells, "%llx %llu %63s %llx %3s", &address, &size, shape, &site, reach) == 5) {
        uint64_t i = (address + 16 - base) / 16;
        if (i >= slots || reach[0] == 'R') continue;
        uint64_t count = *(const uint64_t *)(d + i * 16 - 16);
        if (count >= (1ULL << 32)) continue;
        leaked++;
        if (count < named[i]) over++;
        if (count > named[i]) {
            owed++; references += count - named[i];
            printf("%llx %llu %s %llx L %llu\n", address, size, shape, site, (unsigned long long)(count - named[i]));
        }
    }
    fprintf(stderr, "rcowed: %llu references no cell accounts for, on %llu of %llu leaked cells; %llu leaked cells are named by more payload words than their count (stale words)\n",
        (unsigned long long)references, (unsigned long long)owed, (unsigned long long)leaked, (unsigned long long)over);
    return 0;
}
