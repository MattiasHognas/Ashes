// expect: used! 0 6 14 42 988895 23 6 | 0 6 14 42 988895 23 6 | 1000
// A function matches the result of a call and returns a closure over its parts, a record holding a
// list the call built for it. Where the closure stays in the arena it takes a copy of the record,
// which nothing else holds, and the call's result is released. A record whose list ends in a tail
// others share is not copied. Loops of 0, 1, 2, 7 and 100,000 iterations keep every closure in a
// list, called twice after 1,000 further allocations.
// Beside a used declining thunk: the thunk is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let tail = build(3)([])

let overSharedTail (i: Int) =
    match store(given (z: Int) -> Box(text = "s" + Ashes.Text.fromInt(i), items = "x" :: tail)) with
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

let shared = [overSharedTail(1), overSharedTail(22)]

let spare =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.join(" ")(Ashes.Collection.List.map(given (fs) ->
        0
        |> total(fs)
        |> Ashes.Text.fromInt)(few)) + " " + Ashes.Text.fromInt(total(many)(0)) + " " + Ashes.Text.fromInt(total(shared)(0)) + " " + Ashes.Text.fromInt(lengths(tail)(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " | " + Ashes.Text.fromInt(spare))
