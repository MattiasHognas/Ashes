// expect: v7 v7 after 1000
// A loop's arm builds `Known(label)` from a label matched out of a fresh `Some` a lookup returned,
// in the arena, and the arm's join copies it onto the reference-counted heap. The arena cell
// borrows the label rather than retaining a reference nothing releases; the copy holds its own,
// read after the list it came from is released and a thousand later allocations.
type Resolution =
    | Known(Str)
    | Unknown

let recursive lookupR (label: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (k, v) :: tail ->
            if k == label
            then Some(v)
            else lookupR(label)(tail)

let recursive resolve (key: Str) (known: List((Str, Str))) (depth: Int) =
    if depth > 4
    then Unknown
    else
        match lookupR(key)(known) with
            | Some(label) -> Known(label)
            | None -> resolve(key + "x")(known)(depth + 1)

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength("c" + Ashes.Text.fromInt(n)) - Ashes.Text.byteLength("c" + Ashes.Text.fromInt(n)) + 1)

let show (r: Resolution) =
    match r with
        | Known(l) -> l
        | Unknown -> "unknown"

let resolved = resolve("a")([("q", "w"), ("ax", "v" + Ashes.Text.fromInt(7))])(0)

let first = show(resolved)

let churned = churn(1000)(0)

Ashes.IO.print(first + " " + show(resolved) + " after " + Ashes.Text.fromInt(churned))
