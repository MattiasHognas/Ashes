// Functions constrained by a trait requirement (their unannotated argument is compared with `!=`)
// return values outside the contract's types: a tuple of a string list and a count, a list of
// strings, an optional string. The dictionary chain keeps such a result as an arena value, so its
// final application asks the callee for an arena copy, whether the dictionary is resolved at the
// call or threaded in by another constrained function.
// expect: 11 10 10 20
let labelled selected (n: Int) =
    if selected != []
    then (["d" + Ashes.Text.fromInt(n)], n)
    else ([], 0)

let names selected (n: Int) =
    if selected != []
    then ["a" + Ashes.Text.fromInt(n), "b"]
    else []

let firstName selected (n: Int) =
    if selected != []
    then Some("n" + Ashes.Text.fromInt(n))
    else None

let count selected (n: Int) =
    match labelled(selected)(n) with
        | (timing, _count) -> Ashes.Collection.List.length(timing)

let threaded selected (n: Int) = count(selected)(n) + count(selected)(n + 1)

let present (selected: List(Int)) (n: Int) =
    match firstName(selected)(n) with
        | Some(name) -> Ashes.Text.length(name) - Ashes.Text.length(name) + 1
        | None -> 0

let recursive rounds (k: Int) (direct: Int) (listed: Int) (optional: Int) (forwarded: Int) =
    if k == 0
    then Ashes.Text.fromInt(direct + count([k])(k)) + " " + Ashes.Text.fromInt(listed / 2) + " " + Ashes.Text.fromInt(optional) + " " + Ashes.Text.fromInt(forwarded)
    else
        rounds(k - 1)(direct + count([k])(k))(listed + Ashes.Collection.List.length(names([k])(k)))(optional + present([k])(k))(forwarded + threaded([k])(k))

0
|> rounds(10)(0)(0)(0)
|> Ashes.IO.print
