// expect: lambda_7 lambda_9! lambda_7 lambda_9! after 1000
// An arm builds `Known(label)` in the arena from a label matched out of a fresh `Some` a lookup
// just returned (the list's own string, or a fresh one), and the arm's normalization copies the
// cell onto the reference-counted heap. The arena cell borrows the label, so the label's release
// waits until the copy has taken its own reference: the copies are read after the lookup's list
// is released and a thousand later allocations.
type Resolution =
    | Known(Str)
    | Unknown

let recursive lookup (label: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (candidate, value) :: tail ->
            if candidate == label
            then Some(value)
            else lookup(label)(tail)

let recursive lookupFresh (label: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (candidate, value) :: tail ->
            if candidate == label
            then Some(value + "!")
            else lookupFresh(label)(tail)

let resolveOnce (key: Str) known =
    match lookup(key)(known) with
        | Some(label) -> Known(label)
        | None -> Unknown

let recursive resolveLoop (key: Str) known (depth: Int) =
    if depth > 4
    then Unknown
    else
        match lookupFresh(key)(known) with
            | Some(label) -> Known(label)
            | None -> resolveLoop(key + "x")(known)(depth + 1)

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength("c" + Ashes.Text.fromInt(n)) - Ashes.Text.byteLength("c" + Ashes.Text.fromInt(n)) + 1)

let show (r: Resolution) =
    match r with
        | Known(l) -> l
        | Unknown -> "unknown"

let probe (n: Int) =
    (let known = [("main", "lambda_" + Ashes.Text.fromInt(n)), ("ax", "lambda_" + Ashes.Text.fromInt(n + 2))]
    in (resolveOnce("main")(known), resolveLoop("a")(known)(0)))

let pair = probe(7)

let first =
    match pair with
        | (once, looped) -> show(once) + " " + show(looped)

let churned = churn(1000)(0)

let second =
    match pair with
        | (once, looped) -> show(once) + " " + show(looped)

Ashes.IO.print(first + " " + second + " after " + Ashes.Text.fromInt(churned))
