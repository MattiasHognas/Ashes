// expect: used! 0 14 30 78 1300000 6/7 | 0 14 30 78 1300000 6/7 | 21500 3893
// A function matches the result of a call and returns a closure over one part of it, a constructor
// holding closures and a list. The closure is counted and holds a reference of its own to the part,
// so the result is released with the match, also where two closures hold the same part and where the
// result is bound first. Loops of 0, 1, 2, 6 and 100,000 iterations keep every closure in a list,
// called twice after 1,000 further allocations.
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

type Action =
    | Action(Int -> Int)
    | Many(List(Str), Int -> Int)

let run (a: Action) (k: Int) =
    match a with
        | Action(f) -> f(k)
        | Many(xs, f) ->
            k
            |> lengths(xs)
            |> f

let store f = (f(0), 1)

let maker (i: Int) =
    given (z: Int) ->
        let xs = build(i % 3 + 1 + z)([])
        in
            if i % 2 == 0
            then
                Action(given (k: Int) -> lengths(xs)(k))
            else
                Many(xs)(given (k: Int) -> k + 1)

let overPart (i: Int) =
    match i
    |> maker
    |> store with
        | (a, n) ->
            given (k: Int) -> run(a)(n + k)

let twoOverPart (i: Int) =
    match i
    |> maker
    |> store with
        | (a, n) ->
            (given (k: Int) -> run(a)(n + k), given (k: Int) -> run(a)(n + k + 1))

let overLet (i: Int) =
    (let pair =
        i
        |> maker
        |> store
    in
        match pair with
            | (a, n) ->
                given (k: Int) -> run(a)(n + k))

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(overPart(i) :: overLet(i) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let recursive spin (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        match twoOverPart(i) with
            | (f, g) -> spin(i - 1)(acc + f(1) + g(1) + overPart(i)(2))

let few = [keep(0)([]), keep(1)([]), keep(2)([]), keep(6)([])]

let many = keep(100000)([])

let pair = twoOverPart(4)

let spare =
    lengths(build(1000)([]))(0)

let callBoth p =
    match p with
        | (f, g) ->
            Ashes.Text.fromInt(f(1)) + "/" + Ashes.Text.fromInt(g(1))

let show u =
    Ashes.Text.join(" ")(Ashes.Collection.List.map(given (fs) ->
        0
        |> total(fs)
        |> Ashes.Text.fromInt)(few)) + " " + Ashes.Text.fromInt(total(many)(0)) + " " + callBoth(pair)

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " | " + Ashes.Text.fromInt(spin(1000)(0)) + " " + Ashes.Text.fromInt(spare))
