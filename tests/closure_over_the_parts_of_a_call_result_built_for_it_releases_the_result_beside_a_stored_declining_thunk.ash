// expect: used! 0 6 14 42 988895 | 0 6 14 42 988895 | 1000
// A function matches the result of a call and returns a closure over its parts, a record holding a
// list the call built for it. Where the closure stays in the arena it takes a copy of the record,
// which nothing else holds, and the call's result is released. Loops of 0, 1, 2, 7 and 100,000
// iterations keep every closure in a list, called twice after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive lengths (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

type Box =
    | text: Str
    | items: List(Str)

let store f = (f(0), 1)

let overOwnParts (i: Int) =
    match store(given (z: Int) -> Box(text = "b" + Ashes.Text.fromInt(i), items = build(i % 3 + z)([]))) with
        | (box, n) ->
            given (k: Int) -> lengths(box.items)(k + n) + Ashes.Text.byteLength(box.text)

let recursive keep (i: Int) acc =
    if i == 0
    then acc
    else keep(i - 1)(overOwnParts(i) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let few = [keep(0)([]), keep(1)([]), keep(2)([]), keep(7)([])]

let many = keep(100000)([])

let spare =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.join(" ")(Ashes.Collection.List.map(given (fs) ->
        0
        |> total(fs)
        |> Ashes.Text.fromInt)(few)) + " " + Ashes.Text.fromInt(total(many)(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " | " + Ashes.Text.fromInt(spare))
