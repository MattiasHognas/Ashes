#!/bin/bash
# usage: exitdump.sh <out-dir> <gigabytes|all> <program> <args...>
# Runs the program under gdb, stops it at exit_group, dumps the reference-counted region into
# <out-dir>/region.bin, and kills it. With a number it dumps the first <gigabytes> GiB, one GiB at a
# time, since gdb holds each dumped range in its own memory. With "all" it dumps every resident
# page of the region, wherever it lies, into a sparse region.bin as long as the committed range:
# use it for anything that runs longer than a few seconds. The runtime never reuses an address of
# the region and gives every block above 4096 bytes a 64 KiB stretch of its own, so a compiler run
# of minutes commits tens of GiB of address space while keeping one or two resident, and the cells
# that are live at its end lie all over that range. A numbered dump that stops short of the
# committed range says so (and <out-dir>/extent.txt holds the range's extent, see rootranges.c):
# its census misses every cell above the window.
# Before the region it dumps the roots rcmark reads into <out-dir>/roots: the resident pages of
# every writable anonymous mapping and of the executable's own writable mappings (rootranges, with
# each mapping's kind in roots/ranges.txt), and every thread's registers. The root bytes are
# reported in <out-dir>/roots.log.
#
# rcmark marks from the live roots only, and for that it has to know where each arena ends: the
# cursor and end words of the scoped arena, the to-space and the blob region, written to
# roots/arenas.txt as "<cursor-slot-hex> <end-slot-hex> <how>". The executable carries no symbol
# for those words (see ARENA SLOTS below), so they are read from the running program:
#   - the scoped arena's, by watching the runtime set it up: from the ELF entry point, the first
#     mapping the program's own code asks for outside the reference-counted range is the arena's
#     first chunk, and the two words of the executable's data that then hold the chunk's first free
#     address and its end are the cursor and the end (each must be found exactly once);
#   - every arena that grows (the to-space and the blob region take their first chunk that way),
#     from the arguments of __ashes_heap_grow, whose address comes from the link map
#     (EXITDUMP_MAP=<linkmap>, by default <program>.map, written by a build with ASHES_LINK_MAP).
# The program runs in the calling directory with its own arguments, as it would without gdb: run
# this script from the directory the program expects (a compiler looks for lib/Ashes there), not
# from this one. The count the program itself printed at exit (ashes-rc-live, with
# ASHES_RC_LEAKCHECK) is written to <out-dir>/live.txt and printed last, and census.sh checks its
# own count against it; a program that printed none, or exited with a failure status, is reported.
# x86-64 Linux only. EXITDUMP_ROOTS=all skips all of it and dumps as before, for rcmark's
# RCMARK_ROOTS=all.
#
# ARENA SLOTS: what stage 0 would have to emit to make the reading above unnecessary is a data
# symbol for each of __ashes_heap_cursor, __ashes_heap_end, __ashes_tospace_cursor,
# __ashes_tospace_end, __ashes_blob_cursor and __ashes_blob_end. Today the linked executable has
# no symbol table, the link map lists the function symbols of .text only, and the debug
# information describes no runtime global. A link map that does list them is used as it is.
T=$(dirname "$(realpath "$0")")
out=$(realpath -m "$1"); gb=$2; shift 2
whole=0; [ "$gb" = all ] && { whole=1; gb=0; }
if [ ! -x "$T/rootranges" ] || [ "$T/rootranges.c" -nt "$T/rootranges" ]; then gcc -O2 -o "$T/rootranges" "$T/rootranges.c" || exit 1; fi
mkdir -p "$out"; rm -rf "$out/region.bin" "$out/roots" "$out/extent.txt"; mkdir -p "$out/roots"
base=$((0x100000000000))
program=$(realpath "$1"); map=${EXITDUMP_MAP:-$program.map}
. "$T/../../../../scripts/selfhost-dev/llvm-runtime.sh"
stage_repo_llvm "$program" || exit 1
symbol() { [ -f "$map" ] && awk -v name="$1" '$3 == name {print $1; exit}' "$map"; }
entry=$(readelf -h "$program" 2>/dev/null | awk '/Entry point address/ {sub(/^0x/, "", $NF); print $NF}')
machine=$(readelf -h "$program" 2>/dev/null | awk -F: '/Machine/ {gsub(/^ +/, "", $2); print $2}')
grow=$(symbol __ashes_heap_grow)
live=1; [ "$EXITDUMP_ROOTS" = all ] && live=0
if [ $live = 1 ] && { [ -z "$entry" ] || [ "$machine" != "Advanced Micro Devices X86-64" ]; }; then
    echo "exitdump: arena cursors are read on x86-64 only; dumping without them (rcmark will mark from all roots)" >&2; live=0
fi
# The executable's text and data ranges as gdb variables, from the stopped process's mappings.
cat > "$out/exemaps.sh" <<'HELPER'
pid=$(cat "$1/pid"); exe=$(readlink "/proc/$pid/exe")
awk -v exe="$exe" 'index($0, exe) == 0 {next}
    {split($1, r, "-"); s = strtonum("0x" r[1]); e = strtonum("0x" r[2])}
    $2 ~ /x/ {if (!tlo || s < tlo) tlo = s; if (e > thi) thi = e}
    $2 ~ /^rw/ {if (!dlo || s < dlo) dlo = s; if (e > dhi) dhi = e}
    END {printf "set $tlo = %d\nset $thi = %d\nset $dlo = %d\nset $dhi = %d\n", tlo, thi, dlo, dhi}' "/proc/$pid/maps"
HELPER
{ echo "set pagination off"; echo "set confirm off"; echo "catch syscall exit_group"
  if [ $live = 1 ]; then
      symbols=0
      for arena in heap tospace blob; do
          c=$(symbol __ashes_${arena}_cursor); e=$(symbol __ashes_${arena}_end)
          [ -n "$c" ] && [ -n "$e" ] && { echo "echo \\nARENA $c $e symbol\\n"; symbols=$((symbols + 1)); }
      done
      if [ $symbols = 3 ]; then echo "run"; echo "pipe info proc | awk '/^process/ {print \$2}' > $out/pid"
      else
          cat <<GDB
break *0x$entry
run
pipe info proc | awk '/^process/ {print \$2}' > $out/pid
shell bash $out/exemaps.sh $out > $out/exemaps.gdb
source $out/exemaps.gdb
delete \$bpnum
catch syscall mmap
set \$mm = \$bpnum
set \$cslot = 0
set \$eslot = 0
set \$stops = 0
set \$exited = 0
while \$eslot == 0 && \$stops < 256 && !\$exited
  continue
  set \$stops = \$stops + 1
  if \$orig_rax == 231
    set \$exited = 1
  else
    if \$rax > 0 && \$pc >= \$tlo && \$pc < \$thi && (\$rax < $base || \$rax >= $base + 0x40000000000)
      set \$first = (unsigned long)\$rax + 8
      set \$last = (unsigned long)\$rax + (unsigned long)\$rsi - 8
      set \$steps = 0
      while \$steps < 64 && \$eslot == 0
        stepi
        set \$steps = \$steps + 1
        find /g \$dlo, \$dhi - 1, \$last
        if \$numfound == 1
          set \$found = (unsigned long)\$_
          find /g \$dlo, \$dhi - 1, \$first
          if \$numfound == 1
            set \$cslot = (unsigned long)\$_
            set \$eslot = \$found
          end
        end
      end
    end
  end
end
delete \$mm
if \$eslot != 0
  printf "\\nARENA %lx %lx init\\n", \$cslot, \$eslot
end
GDB
          if [ -n "$grow" ]; then
              cat <<GDB
set \$g0 = 0
set \$g1 = 0
set \$g2 = 0
set \$g3 = 0
set \$g4 = 0
set \$g5 = 0
set \$g6 = 0
set \$g7 = 0
set \$grown = 0
break *0x$grow if \$rdi != \$cslot && \$rdi != \$g0 && \$rdi != \$g1 && \$rdi != \$g2 && \$rdi != \$g3 && \$rdi != \$g4 && \$rdi != \$g5 && \$rdi != \$g6 && \$rdi != \$g7
while !\$exited
  continue
  if \$pc == 0x$grow
    printf "\\nARENA %lx %lx grow\\n", \$rdi, \$rsi
    eval "set \$g%d = (unsigned long)\$rdi", \$grown % 8
    set \$grown = \$grown + 1
  else
    set \$exited = 1
  end
end
GDB
          else
              echo "echo \\nARENA-MISSING __ashes_heap_grow is in no link map ($map): the to-space and the blob region are not read\\n"
              echo "if !\$exited"; echo "  continue"; echo "end"
          fi
      fi
  else
      echo "run"; echo "pipe info proc | awk '/^process/ {print \$2}' > $out/pid"
  fi
  echo "printf \"\\nEXIT-STATUS %d\\n\", (int)\$rdi"
  regionMode=; [ $whole = 1 ] && regionMode=region
  echo "shell $T/rootranges \$(cat $out/pid) $out $regionMode > $out/roots.gdb 2> $out/roots.log"
  echo "source $out/roots.gdb"
  echo "pipe thread apply all info registers | cat > $out/roots/registers.txt"
  for ((i = 0; i < gb; i++)); do
      echo "dump binary memory $out/chunk.bin $((base + i * 1073741824)) $((base + (i + 1) * 1073741824))"
      echo "shell cat $out/chunk.bin >> $out/region.bin && rm $out/chunk.bin"
  done
  echo "kill"; } > "$out/dump.gdb"
gdb -q -batch -x "$out/dump.gdb" --args "$@" > "$out/gdb.log" 2>&1
if [ $live = 1 ]; then
    awk '$1 == "ARENA" && NF == 4 && !seen[$2 " " $3]++ {print $2, $3, $4}' "$out/gdb.log" > "$out/roots/arenas.txt"
    grep -h '^ARENA-MISSING' "$out/gdb.log" >&2
    [ -s "$out/roots/arenas.txt" ] || echo "exitdump: no arena cursor was read; rcmark will mark from all roots" >&2
    echo "exitdump: arenas $(tr '\n' ';' < "$out/roots/arenas.txt")"
fi
cat "$out/roots.log"; du -sb "$out/roots"
committed=$(awk '{print $1; exit}' "$out/extent.txt" 2>/dev/null)
if [ $whole = 0 ] && [ -n "$committed" ] && [ "$committed" -gt $((gb * 1073741824)) ]; then
    echo "exitdump: WARNING: the reference-counted region is committed up to $((committed / 1048576)) MiB from its base and the dump holds the first $((gb * 1024)) MiB: every cell above the window is missing from it. Dump again with \"all\" in place of $gb" >&2
fi
ls -la "$out/region.bin"
sed -n 's/^ashes-rc-live \([0-9][0-9]*\).*/\1/p' "$out/gdb.log" | tail -1 > "$out/live.txt"
status=$(sed -n 's/^EXIT-STATUS //p' "$out/gdb.log" | tail -1)
[ "${status:-0}" != 0 ] && echo "exitdump: WARNING: the program exited with status $status; this is the dump of a failed run" >&2
if [ -s "$out/live.txt" ]; then echo "exitdump: the program ended with ashes-rc-live $(cat "$out/live.txt")"
else echo "exitdump: the program printed no ashes-rc-live line (built without the leak check, or it did not reach its exit); its last lines:" >&2; grep -av "^$" "$out/gdb.log" | tail -4 >&2; fi
