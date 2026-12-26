// expect: 2002qq 2002q qqrr 2aab aa6xx9 sssttt 2002uu/2002vv 8wwww 5!!
// A local function read at one type only is lowered at that type. Inside it, a let holds a tuple, a
// list or a record of functions with a trait requirement (`y + y`) beside the local function's own
// parameter, and what the match takes out of it is applied to that parameter: the let's value waits
// for its evidence, which is the settled type's and not a parameter of the local function.
type Pair(A, B) =
    | first: A -> A
    | second: B

let twoFunctions (n: Int) =
    (let two x =
        let p =
            (given (y) -> y + y, given (z) -> z + z, x)
        in
            match p with
                | (f, g, d) -> (f(1000 + f(n) - 1), g(d))
    in
        match two("q") with
            | (c, d) -> Ashes.Text.fromInt(c) + d)

let oneFunction (n: Int) =
    (let one x =
        let p =
            (given (y) -> y + y, x)
        in
            match p with
                | (f, d) -> (f(1000 + f(n) - 1), d)
    in
        match one("q") with
            | (c, d) -> Ashes.Text.fromInt(c) + d)

let sameParameter (n: Int) =
    (let one x w =
        let p =
            (given (z) -> z + z, x)
        in
            match p with
                | (g, d) -> g(d) + g(w)
    in one("q")("r"))

let twoTypes (n: Int) =
    (let one x =
        let p =
            (given (y) -> y + y, x)
        in
            match p with
                | (f, d) ->
                    match p with
                        | (g, e) -> (f(n), g("a"), e, d + d)
    in
        match one("b") with
            | (a, b, c, _) -> Ashes.Text.fromInt(a) + b + c)

let threeFunctions (n: Int) =
    (let three x =
        let p =
            (given (y) -> y + y, given (z) -> z + z, given (w) -> w * w)
        in
            match p with
                | (f, g, h) ->
                    f(x) + Ashes.Text.fromInt(g(n + 2)) + "xx" + Ashes.Text.fromInt(h(n + 2))
    in three("a"))

let listed (n: Int) =
    (let both x =
        let p =
            [given (y) -> y + y + y, given (z) -> z]
        in
            match p with
                | f :: g :: _ ->
                    x
                    |> f
                    |> g
                | _ -> x
    in both("s") + both("t"))

let nested (n: Int) =
    (let outer x =
        let inner y =
            let p =
                (given (a) -> a + a, given (b) -> b + b, y)
            in
                match p with
                    | (f, g, d) -> (f(1000 + f(n) - 1), g(d))
        in
            match inner(x) with
                | (c, d) -> Ashes.Text.fromInt(c) + d
    in outer("u") + "/" + outer("v"))

let recorded (n: Int) =
    (let held x =
        let p =
            Pair(first = given (y) -> y + y, second = x)
        in
            match p with
                | Pair(f, d) ->
                    Ashes.Text.fromInt(n + 7) + f(f(d))
    in held("w"))

let twice (n: Int) =
    (let add x =
        let p =
            (given (y) -> y + y, x)
        in
            match p with
                | (f, d) -> f(d)
    in Ashes.Text.fromInt(add(n) + 3) + add("!"))

[twoFunctions(1), oneFunction(1), sameParameter(1), twoTypes(1), threeFunctions(1), listed(1), nested(1), recorded(1), twice(1)]
|> Ashes.Text.join(" ")
|> Ashes.IO.print
