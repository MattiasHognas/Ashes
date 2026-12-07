/^[^ \t]/ { kind = $1 }
kind == "type" && /^[ \t]*\|/ && /->/ && !/::/ { print FILENAME ":" FNR ":" $0 }
kind == "type" && /^type .*=.*->/ { print FILENAME ":" FNR ":" $0 }
