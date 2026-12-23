// expect: used! 55506 24 24 43 1515012 5 | 55506 24 24 43 1515012 5 1000 1515012,91
// A loop rebuilds a closure parameter over a pair a call makes of that parameter, and hands the
// parameter on to another: returned, kept in a list, captured, two exchanged and three rotated. The
// new closure stays in the arena, and the reference the loop took for the call was counted in a word
// in front of it, which belonged to another value. 0, 1, 2 and 1,000 rounds, in ordinary code and in
// parallel workers, read twice after 1,000 further allocations.
// Beside a declining thunk that data keeps.
import Ashes.Task.Parallel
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

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let both p x =
    match p with
        | (f, g) -> f(x) + g(x)

let pair f g = (f, g)

let recursive older (i: Int) (f: Int -> Int) (b: Int -> Int) =
    if i <= 0
    then b
    else
        let p =
            i % 5
            |> mk
            |> pair(f)
        in
            older(i - 1)(given (x: Int) -> both(p)(x))(f)

let recursive swap (i: Int) (f: Int -> Int) (b: Int -> Int) =
    if i <= 0
    then b
    else
        let p =
            i % 5
            |> mk
            |> pair(f)
        in
            swap(i - 1)(b)(given (x: Int) -> both(p)(x))

let recursive turn (i: Int) (a: Int -> Int) (b: Int -> Int) (c: Int -> Int) =
    if i <= 0
    then c
    else
        let p =
            i % 5
            |> mk
            |> pair(a)
        in
            turn(i - 1)(b)(c)(given (x: Int) -> both(p)(x))

let recursive gather (i: Int) (f: Int -> Int) (b: Int -> Int) acc =
    if i <= 0
    then b :: acc
    else
        let p =
            i % 5
            |> mk
            |> pair(f)
        in
            gather(i - 1)(given (x: Int) -> both(p)(x))(f)(b :: acc)

let recursive captured (i: Int) (f: Int -> Int) (b: Int -> Int) =
    if i <= 0
    then
        given (x: Int) -> b(x) * 2
    else
        let p =
            i % 5
            |> mk
            |> pair(f)
        in
            captured(i - 1)(given (x: Int) -> both(p)(x))(f)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let shared = mk(4)

let round (n: Int) =
    older(n)(mk(1))(mk(2))(1) + swap(n)(mk(1))(mk(2))(1) + turn(n)(mk(1))(mk(2))(mk(3))(1) + total([] |> gather(n)(mk(1))(mk(2)))(0) + captured(n)(mk(1))(mk(2))(1) + older(n)(shared)(shared)(1)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(older(i % 4)(mk(1))(shared) :: swap(i % 4)(shared)(mk(2)) :: turn(i % 5)(mk(1))(shared)(mk(3)) :: captured(i % 3)(shared)(mk(1)) :: acc)

let kept = keep(2000)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(round(0)) + " " + Ashes.Text.fromInt(round(1)) + " " + Ashes.Text.fromInt(round(2)) + " " + Ashes.Text.fromInt(round(1000)) + " " + Ashes.Text.fromInt(shared(1))

let workers =
    match Ashes.Task.Parallel.both(given (_u) -> round(1000))(given (_u) -> round(0) + round(1) + round(2)) with
        | (long, short) -> Ashes.Text.fromInt(long) + "," + Ashes.Text.fromInt(short)

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise) + " " + workers)
