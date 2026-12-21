#!/bin/bash
# usage: census.sh <region.bin> <linkmap> <out-dir> [roots-dir]
# Exit census of a region dump (exitdump.sh): every live RC cell counted once, under its size
# class and shape and under the function that allocated it (a program built with
# ASHES_RC_SITES=1; "?" for every cell otherwise). Writes by-shape.txt and by-site.txt, each line
# "<cells> <bytes> <key> <share of cells> <share of bytes> <unreachable cells> <unreachable bytes>
# <leak roots>", by-site-named.txt with the function's origin from <linkmap>.names when that file
# exists, by-via.txt with the cells a copy routine allocated keyed "<routine>:<caller>" (the
# shares are of those cells), total.txt and headline.txt.
# With the roots exitdump.sh writes (roots-dir, by default the roots directory beside the dump)
# rcmark marks every cell reachable from the live roots: the registers, each stack above its stack
# pointer, the executable's data and each arena below its cursor. An unreachable cell is a sure
# leak and a reachable one at most still held at exit, since the mark is conservative; a leak root
# is an unreachable cell no other unreachable cell names, the top of a leaked structure, and its
# site is where the missing release belongs. Without roots the three columns are 0 and mean
# nothing.
# headline.txt is the one line to quote: the cells live at exit, the cells reachable from the live
# roots, and the difference, which leaked. RCMARK_ROOTS=all marks from every dumped byte, as the
# census did before it read the arena cursors, and says so in the headline: dead arena space and
# other libraries' data then hide most of a leak as reachable, so its "unreachable" is a floor
# only. Run the census twice, into two directories, to compare the two.
T=$(dirname "$(realpath "$0")"); dump=$1; map=$2; out=$3; roots=${4:-$(dirname "$dump")/roots}
for tool in rcwalk rcmark rcsites rcowed; do
    if [ ! -x "$T/$tool" ] || [ "$T/$tool.c" -nt "$T/$tool" ]; then gcc -O2 -o "$T/$tool" "$T/$tool.c" || exit 1; fi
done
export LC_ALL=C
mkdir -p "$out"; rm -f "$out/headline.txt" "$out/by-root.txt" "$out/by-root-named.txt" "$out/by-owed.txt" "$out/by-owed-named.txt"
if [ -d "$roots" ]; then walk=("$T/rcmark" "$dump" "$roots"); else walk=("$T/rcwalk" "$dump"); fi
# With CENSUS_OWED=1 the cells are kept in cells.txt for the count check below.
keep=/dev/null; [ -n "$CENSUS_OWED" ] && [ -d "$roots" ] && keep="$out/cells.txt"
tally='key == "via" && $6 == "-" {next} {k = key == "shape" ? $1"_"$2 : key == "via" ? $6":"$3 : $3; c[k]++; b[k] += $1; t++; tb += $1; if ($5 == "U" || $5 == "L") {u[k]++; ub[k] += $1; tu++; tub += $1} if ($5 == "L") {l[k]++; tl++}}
  END {for (k in c) printf "%d %d %s %.2f%% %.2f%% %d %d %d\n", c[k], b[k], k, 100*c[k]/t, 100*b[k]/tb, u[k], ub[k], l[k]; printf "TOTAL %d cells %d bytes, unreachable %d cells %d bytes, %d leak roots\n", t, tb, tu, tub, tl > total}'
"${walk[@]}" 2> "$out/walk.log" | tee "$keep" | "$T/rcsites" "$map" \
  | tee >(awk -v key=shape -v total="$out/total.txt" "$tally" | sort -k1 -n -r > "$out/by-shape.txt") \
    >(awk -v key=via -v total=/dev/null "$tally" | sort -k1 -n -r > "$out/by-via.txt") \
  | awk -v key=site -v total=/dev/null "$tally" | sort -k1 -n -r > "$out/by-site.txt"
sleep 1
sed -n 's/^rcmark: HEADLINE //p' "$out/walk.log" > "$out/headline.txt"
# The program's own count at exit (exitdump.sh leaves it in live.txt beside the dump) against the
# cells counted here. The program counts every allocation and every release, so its figure is the
# true one; a lower count here means cells the dump does not hold: a dump of the first GiBs of a
# region that is committed further (extent.txt beside the dump, and rcmark's warning about words
# naming addresses above the dump), or a dump of another run. The census of such a dump ranks only
# the cells allocated early in the run.
said=$(cat "$(dirname "$dump")/live.txt" 2>/dev/null); counted=$(awk '$1 == "TOTAL" {print $2}' "$out/total.txt" 2>/dev/null)
if [ -n "$said" ] && [ "$said" != "${counted:-0}" ]; then
  committed=$(awk '{print $1; exit}' "$(dirname "$dump")/extent.txt" 2>/dev/null); held=$(stat -L -c %s "$dump")
  why="the dump is not of the run that printed it, or it does not hold the whole region (see walk.log)"
  [ -n "$committed" ] && [ "$committed" -gt "$held" ] && why="the region is committed up to $((committed / 1048576)) MiB and the dump holds $((held / 1048576)) MiB: $((said - ${counted:-0})) cells lie above it, dump with exitdump.sh all"
  echo "census: WARNING: the program reported ashes-rc-live $said, the dump holds ${counted:-0} live cells; $why" >&2
fi
names() { [ -f "$map.names" ] && awk -F'\t' -v first="$2" -v last="$3" 'function named(k) {return k in n ? n[k] : k} NR==FNR {n[$1]=$3; next} {for (i = first; i <= last; i++) $i = named($i); print}' OFS='\t' "$map.names" "$1" > "${1%.txt}-named.txt"; }
[ -f "$map.names" ] && awk 'NR==FNR {split($0, f, "\t"); n[f[1]]=f[3]; next} {print $0, ($3 in n ? n[$3] : "")}' "$map.names" "$out/by-site.txt" > "$out/by-site-named.txt"
# With RCMARK_HOLDERS set, rcmark also credits every unreachable cell to the leak root holding it,
# and by-holder.txt lists "<cells> <bytes> <cell function> <cell via> <root function> <root via>
# <roots> <root shape>" per pair (named from <linkmap>.names when that file exists): the structure
# a site's leaked cells hang under, how many leak roots hold them and what those roots are, as
# by-shape keys a cell (the last two only from an rcmark that records them). A site a copy routine
# packed (its own site above the calling function, as rcsites
# reads it) is credited to the caller, with the routine as its via; "-" otherwise.
# by-root.txt sums the same credit per root site, tab-separated "<roots> <cells> <bytes>
# <root function> <root via>": how many leak roots a site allocated and what they hold, each cell
# credited to one root only (the first in address order that reaches it), so the column adds up to
# the leaked cells. The credit follows payload words whatever their type, and a leaked cell whose
# fields were moved out still names whatever was allocated there since: read a large figure as
# "this root reaches that much", not as proof that it owns it.
if [ -n "$RCMARK_HOLDERS" ] && [ -f "$RCMARK_HOLDERS" ]; then
  gawk -v byroot="$out/by-root.txt" 'function find(a,   lo, hi, mid) {lo = 1; hi = n; while (lo <= hi) {mid = int((lo + hi) / 2); if (s[mid] <= a) {if (a < s[mid] + z[mid]) return f[mid]; lo = mid + 1} else hi = mid - 1} return "?"}
    function site(hex) {if (length(hex) > 12) {via = find(strtonum("0x" substr(hex, 1, length(hex) - 8))); return find(strtonum("0x" substr(hex, length(hex) - 7)))} via = "-"; return find(strtonum("0x" hex))}
    FILENAME == ARGV[1] {n++; s[n] = $1; z[n] = $2; f[n] = $3; next}
    {cell = site($3); cellVia = via; root = site($4); k = cell " " cellVia " " root " " via; if (NF >= 6) {k = k " " $6; r[k] += $5} c[k] += $1; b[k] += $2
     rk = root "\t" via; rc[rk] += $1; rb[rk] += $2; rr[rk] += $5}
    END {for (k in c) {split(k, p, " "); print c[k], b[k], p[1], p[2], p[3], p[4], (k in r ? r[k] " " p[5] : "")}
         for (k in rc) printf "%d\t%d\t%d\t%s\n", rr[k], rc[k], rb[k], k | ("sort -t\"\t\" -k2 -n -r > " byroot)}' <(gawk '{printf "%d %d %s\n", strtonum("0x"$1), strtonum("0x"$2), $3}' "$map" | sort -n -k1) "$RCMARK_HOLDERS" \
    | sort -k1 -n -r > "$out/by-holder.txt"
  [ -f "$map.names" ] && awk 'function named(k) {return k in n ? n[k] : k} NR==FNR {split($0, f, "\t"); n[f[1]]=f[3]; next} {print $1, $2, named($3), named($4), named($5), named($6), $7, $8}' "$map.names" "$out/by-holder.txt" > "$out/by-holder-named.txt"
  [ -f "$out/by-root.txt" ] || : > "$out/by-root.txt"
  names "$out/by-root.txt" 4 5
fi
# With CENSUS_OWED=1, by-owed.txt lists the references no cell accounts for, tab-separated
# "<cells> <references> <function> <via>" per site (rcowed): a leaked cell whose count is above
# the number of payload words naming it is held by something that is not a cell, a reference that
# was dropped without a release. Those are the missing releases themselves, where a leak root is
# only the top of what one of them left behind; stale words hide some, so the list is a floor.
if [ "$keep" != /dev/null ]; then
  "$T/rcowed" "$dump" "$out/cells.txt" 2>> "$out/walk.log" | "$T/rcsites" "$map" \
    | paste -d' ' - <("$T/rcowed" "$dump" "$out/cells.txt" 2> /dev/null | awk '{print $6}') \
    | awk '{k = $3 "\t" $6; c[k]++; r[k] += $7} END {for (k in c) printf "%d\t%d\t%s\n", c[k], r[k], k}' | sort -t"	" -k1 -n -r > "$out/by-owed.txt"
  names "$out/by-owed.txt" 3 4
  rm -f "$out/cells.txt"
fi
[ -f "$(dirname "$dump")/roots.log" ] && cat "$(dirname "$dump")/roots.log"
cat "$out/walk.log" "$out/total.txt"; head -30 "$out/by-shape.txt"; echo; head -30 "$out/by-site.txt"
[ -s "$out/headline.txt" ] && { echo; echo "HEADLINE $(cat "$out/headline.txt")"; }
