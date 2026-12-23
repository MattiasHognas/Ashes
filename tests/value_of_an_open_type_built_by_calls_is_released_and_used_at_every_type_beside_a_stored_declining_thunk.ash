// expect: used! 12638 16631 3 6 48 16 8 9046500 | 12638 16631 3 6 48 16 8 9046500
// A let binds a list of results that are errors throughout, of empty lists, of options that are
// none, whose type no value in it settles (`Result(Err, a)`). Each use takes the open part at a type
// of its own, a number here and a string there, and the value is released once. At the top level and
// in a function, 0, 1 and 3,000 elements, and 3,000 such values made in a loop, read twice.
// Beside a declining thunk that data keeps.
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

type Err =
    | Deep(List(Str), Str)
    | Dup(Str)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("n" + Ashes.Text.fromInt(i) :: acc)

let recursive join acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> join(acc + x)(rest)

let failed i =
    if i % 3 == 0
    then
        "d" + Ashes.Text.fromInt(i)
        |> Dup
        |> Error
    else
        "x"
        |> Deep(build(i % 4)([]))
        |> Error

let recursive keep i acc =
    if i == 0
    then acc
    else keep(i - 1)(failed(i) :: acc)

let recursive repeat n x acc =
    if n == 0
    then acc
    else repeat(n - 1)(x)(x :: acc)

let size e =
    match e with
        | Deep(xs, s) ->
            xs
            |> join(s)
            |> Ashes.Text.length
        | Dup(s) -> Ashes.Text.length(s)

let recursive numbers rs acc =
    match rs with
        | [] -> acc
        | Ok(n) :: rest -> numbers(rest)(acc + n)
        | Error(e) :: rest -> numbers(rest)(acc + size(e))

let recursive texts rs acc =
    match rs with
        | [] -> acc
        | Ok(s) :: rest -> texts(rest)(acc + Ashes.Text.length(s) * 1000)
        | Error(e) :: rest -> texts(rest)(acc + size(e))

let none = keep(0)([])

let one = keep(1)([])

let kept = keep(3000)([])

let empties = repeat(4)([])([])

let nones = repeat(3)(None)([])

let recursive lengths xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc * 2 + Ashes.Collection.List.length(x))

let inFunction n =
    (let local = keep(n)([])
    in numbers(Ok(5) :: local)(0) + texts(Ok("abc") :: local)(0))

let recursive rounds i acc =
    if i == 0
    then acc
    else rounds(i - 1)(acc + inFunction(i % 4))

let show u =
    Ashes.Text.fromInt(numbers(Ok(7) :: kept)(0)) + " " + Ashes.Text.fromInt(texts(Ok("four") :: kept)(0)) + " " + Ashes.Text.fromInt(numbers(none)(1) + texts(none)(2)) + " " + Ashes.Text.fromInt(numbers(one)(0) + texts(one)(0)) + " " + Ashes.Text.fromInt(lengths([1, 2, 3] :: empties)(0)) + " " + Ashes.Text.fromInt(lengths(["a"] :: empties)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(Some(1) :: nones) + Ashes.Collection.List.length(Some("s") :: nones)) + " " + Ashes.Text.fromInt(rounds(3000)(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit))
