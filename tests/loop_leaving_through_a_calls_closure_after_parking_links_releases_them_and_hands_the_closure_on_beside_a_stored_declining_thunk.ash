// expect: used! 0 8 17 401 | 0 8 17 401 3100 833 7 89 44 1000
// A loop parks the closure each round hands to a call, and leaves through an exit returning the
// closure another call made, beside an exit returning its parameter: the links still in the
// loop's slots are dead behind that closure. The same with the exit's closure bound to a name
// first. 0, 1, 2 and 100,000 rounds, results applied at once, kept in a list and read twice after
// 1,000 further allocations, the loops run by parallel workers, and under a handler.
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

let recursive build (i: Int) (acc: List(Int)) =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let same x = x

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let both p x =
    match p with
        | (f, g) -> f(x) + g(x)

let pair f g = (f, g)

let recursive nested (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        if i == 100
        then mk(i % 7)
        else
            let p =
                1
                |> mk
                |> same
                |> pair(f)
            in
                nested(i - 1)(given (x: Int) -> both(p)(x) - x)

let recursive flat (i: Int) (f: Int -> Int) =
    match i with
        | 0 -> f
        | 100 -> mk(i % 7)
        | _ ->
            let p =
                1
                |> mk
                |> same
                |> pair(f)
            in
                flat(i - 1)(given (x: Int) -> both(p)(x) - x)

let recursive named (i: Int) (f: Int -> Int) =
    if i == 100
    then
        let g = mk(i % 5)
        in g
    else
        let p =
            1
            |> mk
            |> same
            |> pair(f)
        in
            named(i - 1)(given (x: Int) -> both(p)(x) - x)

let recursive applied (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        applied(n - 1)(acc + nested(100 + n % 3)(mk(2))(5) + flat(100 + n % 3)(mk(3))(5) + nested(n % 3)(mk(2))(5) + flat(n % 3)(mk(1))(5) + named(100 + n % 3)(mk(1))(2))

let recursive kept (i: Int) acc =
    if i <= 0
    then acc
    else
        kept(i - 1)(named(100 + i % 3)(mk(1)) :: nested(100 + i % 2)(mk(i % 4)) :: flat(i % 3)(mk(2)) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let recursive repeated (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        repeated(n - 1)(acc + total(kept(n % 3)([]))(0))

let worker (n: Int) =
    nested(100 + n)(mk(n))(1) + flat(100 + n)(mk(2))(2) + named(100 + n)(mk(1))(3) + total(kept(n)([]))(0)

let none = kept(0)([])

let one = kept(1)([])

let two = kept(2)([])

let many = kept(50)([])

let long =
    nested(100100)(mk(1))(1) + flat(100100)(mk(1))(1) + named(100100)(mk(1))(1)

let recursive sum xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let workers =
    sum(Ashes.Task.Parallel.map(worker)([0, 1, 2, 3]))(0)

capability Ask =
    | ask : Int -> Int

let under (k: Int) =
    handle let a = Ask.ask(k)
    in
        nested(100 + a)(mk(a))(1) + flat(100 + a)(mk(2))(2) + named(100 + a)(mk(1))(3) with
        | Ask.ask(u) ->
            let r = resume(u)
            in r + 1

let handled =
    sum(Ashes.Task.Parallel.map(under)([1, 2, 3]))(0) + under(4)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(none)(0)) + " " + Ashes.Text.fromInt(total(one)(0)) + " " + Ashes.Text.fromInt(total(two)(0)) + " " + Ashes.Text.fromInt(total(many)(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(applied(100)(0)) + " " + Ashes.Text.fromInt(repeated(100)(0)) + " " + Ashes.Text.fromInt(long) + " " + Ashes.Text.fromInt(workers) + " " + Ashes.Text.fromInt(handled) + " " + Ashes.Text.fromInt(noise))
