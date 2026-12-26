// expect: 11,11,9;11,11,9;n0+0n1:7;n3n4,n5n6:4;1000
// A map on workers answers a list of lists of texts, a type without an arena copy, through a
// function: each split appends the two halves it was handed, which it owns and releases. The
// same for a chosen grain, `both` with such a list beside a number on either side, and a list
// one level deeper. Read after 1,000 further allocations.
import Ashes.Task.Parallel
let num (n: Int) = Ashes.Text.fromInt(n)

let row (n: Int) = ["n" + num(n), "row", num(n * 1000)]

let deep (n: Int) = [["n" + num(n)], ["n" + num(n + 1)]]

let recursive length (xs: List(Str)) (sum: Int) =
    match xs with
        | [] -> sum
        | x :: rest -> length(rest)(sum + Ashes.Text.byteLength(x))

let recursive widths (rows: List(List(Str))) =
    match rows with
        | [] -> []
        | r :: rest ->
            num(length(r)(0)) :: widths(rest)

let recursive flat (rows: List(List(Str))) =
    match rows with
        | [] -> ""
        | r :: rest -> Ashes.Text.join("")(r) + flat(rest)

let recursive flatAll (blocks: List(List(List(Str)))) =
    match blocks with
        | [] -> []
        | b :: rest -> flat(b) :: flatAll(rest)

let mapped (n: Int) = Ashes.Task.Parallel.map(row)([n, n + 10, 1])

let grained (n: Int) = Ashes.Task.Parallel.mapGrained(2)(row)([n, n + 10, 1])

let beside (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> [[num(n)], ["n1"]])(given (_u) -> n + 7) with
        | (rows, k) -> "n" + Ashes.Text.join("+")(["0", flat(rows)]) + ":" + num(k)

let deeper (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> n + 1)(given (_u) -> Ashes.Task.Parallel.map(deep)([n, n + 2])) with
        | (k, blocks) ->
            Ashes.Text.join(",")(flatAll(blocks)) + ":" + num(k)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let a = mapped(12)

let b = grained(12)

let d = beside(0)

let e = deeper(3)

let noise = churn(1000)([])

let show rows =
    rows
    |> widths
    |> Ashes.Text.join(",")

Ashes.IO.print(show(a) + ";" + show(b) + ";" + d + ";" + e + ";" + num(noise))
