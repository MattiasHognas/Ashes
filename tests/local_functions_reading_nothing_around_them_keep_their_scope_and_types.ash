// expect: 22 xx 6 24 9 1+2+ 3 ab,cd 12 inner outer 10 01 7 [5][6]
// Local functions whose bodies read top-level names or each other only, in every place such a
// function can stand: used at two types and at one, of the same name in two functions, under a
// parameter and a pattern of the same name, inside another local function, in a member of a
// recursive group, made in a branch, stored in a list, handed to a function, and beside one
// that reads a parameter and one that reads its own function's name.
let shown (n: Int) = Ashes.Text.fromInt(n)

let twice (n: Int) =
    (let both x = x + x
    in
        let same x = x
        in
            shown(both(n)) + " " + same(both("x")))

let sums (n: Int) =
    (let recursive go (i: Int) (acc: Int) =
        if i == 0
        then acc
        else go(i - 1)(acc + i)
    in go(n)(0))

let products (n: Int) =
    (let recursive go (i: Int) (acc: Int) =
        if i == 0
        then acc
        else go(i - 1)(acc * i)
    in go(n)(1))

let shadowed (pick: Int -> Int) (n: Int) =
    (let outer = pick(n)
    in
        let pick (x: Int) = x + 1
        in
            match Some(given (x) -> x * 0 + outer) with
                | Some(pick) -> pick(n)
                | None -> pick(n))

let joined (xs: List(Int)) =
    (let recursive listed ys =
        match ys with
            | [] -> ""
            | y :: rest ->
                let marked (z: Int) = shown(z) + "+"
                in marked(y) + listed(rest)
    in listed(xs))

let recursive depth (n: Int) =
    (let step (k: Int) =
        if k == 0
        then 0
        else depth(k - 1) + 1
    in step(n))

let pairs (tag: Str) =
    (let glue (a: Str) (b: Str) = a + b
    in
        let withTag (a: Str) = glue(a)(tag)
        in withTag("a") + "," + glue("c")("d"))

let chosen (n: Int) =
    (let applied =
        if n > 1
        then
            let half (x: Int) = x / 2
            in half
        else
            let double (x: Int) = x * 2
            in double
    in applied(24))

let named (n: Int) =
    (let name (x: Int) = "outer"
    in
        let inside (x: Int) =
            let name (y: Int) = "inner"
            in name(x)
        in inside(n) + " " + name(n))

let recursive even (n: Int) =
    (let digit b =
        if b
        then "1"
        else "0"
    in
        if n == 0
        then digit(true)
        else odd(n - 1))
and odd (n: Int) =
    (let digit b =
        if b
        then "0"
        else "1"
    in
        if n == 0
        then digit(true)
        else even(n - 1))

let stored (n: Int) =
    (let plus (x: Int) = x + 1
    in
        let recursive run fs (x: Int) =
            match fs with
                | [] -> x
                | f :: rest ->
                    x
                    |> f
                    |> run(rest)
        in run([plus, plus, plus])(n))

let mapped (n: Int) =
    (let boxed (x: Int) = "[" + shown(x) + "]"
    in
        [n, n + 1]
        |> Ashes.Collection.List.map(boxed)
        |> Ashes.Text.join(""))

[twice(11), 3
|> sums
|> shown, 4
|> products
|> shown, 3
|> shadowed(given (x) -> x * 3)
|> shown, joined([1, 2]), 3
|> depth
|> shown, pairs("b"), 2
|> chosen
|> shown, named(1), even(4) + odd(2), even(3) + odd(3), 4
|> stored
|> shown, mapped(5)]
|> Ashes.Text.join(" ")
|> Ashes.IO.print
