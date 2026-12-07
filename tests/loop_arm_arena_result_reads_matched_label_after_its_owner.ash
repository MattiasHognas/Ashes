// expect: v7
// A loop's arm builds `Known(label)` in the arena from a label matched out of the `Some` a lookup
// returned, and the join after the match copies that cell onto the reference-counted heap after
// the arm has released its own reference to the label. The arena cell keeps a reference until
// that copy has read it, then gives it up.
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

let resolved = resolve("a")([("q", "w"), ("ax", "v7")])(0)

let first = show(resolved)

let churned = 1000

resolved
|> show
|> Ashes.IO.print
