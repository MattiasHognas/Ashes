// expect: used! 600000 6 13 20 706 318502 | 600000 6 13 20 706 318502 1000
// A call returns a counted closure, says so in its own closure and answers its caller that asks as
// well. The caller that owns the result by the first does not keep it in a slot for the second: the
// closure was released twice, once as the argument it was passed on as and once from the slot.
// Chains of 0, 1, 2 and 100 closures, and 100,000 kept in a list, read twice after 1,000 further
// allocations.
// Beside a used declining thunk: the thunk is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let recursive chain (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let p =
            2
            |> mk
            |> pair(f)
        in
            chain(i - 1)(given (x: Int) -> both(p)(x))

let run (n: Int) (x: Int) =
    chain(n)(mk(1))(x)

let bound (n: Int) (x: Int) =
    (let f = mk(n)
    in f(x) + chain(1)(f)(x))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else rounds(i - 1)(acc + run(i % 4)(i) + bound(i % 3)(1))

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(chain(i % 3)(mk(i % 5)) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let kept = keep(100000)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(run(0)(5)) + " " + Ashes.Text.fromInt(run(1)(5)) + " " + Ashes.Text.fromInt(run(2)(5)) + " " + Ashes.Text.fromInt(run(100)(5)) + " " + Ashes.Text.fromInt(rounds(500)(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
