// A callback parameter returning a tuple of a string list and a count: the caller keeps the
// result as an arena value, so it asks the callee for an arena copy rather than a reference it
// never releases. The results are read at once, stored in a record, returned, and consed onto an
// accumulator, and stay valid there.
// expect: 3 6 d3 d4 d2|d1
type Held =
    | pair: (List(Str), Int)
    | tag: Int

let label (n: Int) =
    if n % 2 == 0
    then (["d" + Ashes.Text.fromInt(n), "e"], n)
    else (["d" + Ashes.Text.fromInt(n)], n * 2)

let readAtOnce (f: Int -> (List(Str), Int)) (n: Int) =
    match f(n) with
        | (names, count) -> Ashes.Collection.List.length(names) + count

let hold (f: Int -> (List(Str), Int)) (n: Int) = Held(pair = f(n), tag = n)

let pass (f: Int -> (List(Str), Int)) (n: Int) = f(n)

let recursive gather (f: Int -> (List(Str), Int)) (n: Int) (acc: List((List(Str), Int))) =
    if n == 0
    then acc
    else gather(f)(n - 1)(f(n) :: acc)

let firstName (pair: (List(Str), Int)) =
    match pair with
        | (name :: _rest, _count) -> name
        | ([], _count) -> "-"

let held = hold(label)(3)

let passed = pass(label)(4)

let gathered = gather(label)(2)([])

let names =
    gathered
    |> Ashes.Collection.List.map(firstName)
    |> Ashes.Collection.List.reverse

Ashes.Text.fromInt(readAtOnce(label)(1)) + " " + Ashes.Text.fromInt(held.tag + readAtOnce(label)(1)) + " " + firstName(held.pair) + " " + firstName(passed) + " " + Ashes.Text.join("|")(names) |> Ashes.IO.print
