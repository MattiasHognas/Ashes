// expect: used! 44 3652
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used")]

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let sum p =
    match p with
        | (f, g) -> f(1) * 10 + g(1)

let recursive called (n: Int) (a: Int -> Int) (b: Int -> Int) =
    match (mk(n % 4), b) with
        | (f, g) ->
            if n <= 0
            then (f, g)
            else called(n - 1)(b)(a)

let recursive rep (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rep(i - 1)(acc + sum(3
        |> mk
        |> called(i % 3)(mk(1))))

let used =
    match storedThunks with
        | t :: _ -> t(0)
        | [] -> ""

Ashes.IO.print(used + " " + Ashes.Text.fromInt(3
|> mk
|> called(2)(mk(2))
|> sum) + " " + Ashes.Text.fromInt(rep(100)(0)))
