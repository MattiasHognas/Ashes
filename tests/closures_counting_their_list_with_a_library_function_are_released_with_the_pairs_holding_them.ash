// expect: 18119 5 1000
// A loop keeps the pairs other loops answer of closures over a list each. The closures count their
// list with List.length, whose own loop is a local function. A closure reading such a function is
// counted as one reading a function without captures is, and is released with the list that holds it.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let recursive swapped (n: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 5)
        in (c, a)
    in
        if n <= 0
        then t
        else swapped(n - 1)(b)(a))

let recursive rotated (n: Int) (a: Int -> Int) (b: Int -> Int) (c: Int -> Int) =
    (let t =
        let d = mk(n % 3)
        in (b, d)
    in
        if n <= 0
        then t
        else
            if n == 7
            then (c, a)
            else rotated(n - 1)(b)(c)(a))

let recursive called (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g)
                else called(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive renewed (n: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (a, c)
    in
        if n <= 0
        then t
        else
            renewed(n - 1)(mk(n % 3))(a))

let sum p =
    match p with
        | (f, g) -> f(1) * 10 + g(1)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + sum(p))

let run (n: Int) =
    (let shared = mk(4)
    in
        let recursive keep (i: Int) acc =
            if i <= 0
            then acc
            else
                keep(i - 1)(swapped(i % 5)(shared)(mk(i % 3)) :: rotated(i % 9)(mk(1))(shared)(mk(2)) :: called(i % 4)(0)(shared)(mk(1)) :: renewed(i % 4)(shared)(shared) :: acc)
        in
            let kept = keep(200)([])
            in
                let noise =
                    []
                    |> build(1000)
                    |> Ashes.Collection.List.length
                in
                    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(shared(1)) + " " + Ashes.Text.fromInt(noise))

1
|> run
|> Ashes.IO.print
