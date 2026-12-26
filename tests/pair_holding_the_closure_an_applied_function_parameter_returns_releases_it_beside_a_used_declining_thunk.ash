// expect: used! 0 5 12 500000 | 0 10 24 1000000 | 5 27 1000
// A function applies its function parameter and returns the resulting closure in a pair. The call
// through the parameter asks for its result, so a closure the callee hands over is released by the
// pair's reader. 0, 1, 2 and 100,000 iterations, and pairs read after 1,000 further allocations.
// Beside a used declining thunk.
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

let store f = (f(0), 1)

let storeTwice (f: Int -> Int -> Int) =
    (let g = f(0)
    in ((g, 1), g(1)))

let maker (i: Int) =
    given (z: Int) ->
        let xs = build(i % 3 + 1 + z)([])
        in
            given (k: Int) -> lengths(xs)(k)

let recursive fresh (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        match i
        |> maker
        |> store with
            | (g, n) -> fresh(i - 1)(acc + g(n))

let recursive twice (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        match i
        |> maker
        |> storeTwice with
            | ((g, n), first) -> twice(i - 1)(acc + g(n) + first)

let recursive collected (i: Int) acc =
    if i == 0
    then acc
    else
        collected(i - 1)(store(maker(i)) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | (g, n) :: rest -> total(rest)(acc + g(n))

let counts (run: Int -> Int) =
    Ashes.Text.join(" ")([0
    |> run
    |> Ashes.Text.fromInt, 1
    |> run
    |> Ashes.Text.fromInt, 2
    |> run
    |> Ashes.Text.fromInt, 100000
    |> run
    |> Ashes.Text.fromInt])

let kept =
    4
    |> maker
    |> store

let many = collected(5)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let late =
    match kept with
        | (g, n) -> g(n)

Ashes.IO.print(usedThunk(0) + " " + counts(given (n) -> fresh(n)(0)) + " | " + counts(given (n) -> twice(n)(0)) + " | " + Ashes.Text.fromInt(late) + " " + Ashes.Text.fromInt(total(many)(0)) + " " + Ashes.Text.fromInt(noise))
