// expect: used! a1%!b2^23b2^c3&7t3/c3/d4@8e5~16e5~inf614;a1%!b2^33b2^;1000
// The declining helper is used: called once, its result printed before the rest.
// A function's let string read only by local closure literals returns a curried stage or a call's
// closure over them; the stages are applied and read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let recursive renderList (xs: List(Str)) =
    match xs with
        | [] -> ""
        | s :: rest -> s + "/" + renderList(rest)

let apply (f: Str -> Str) (k: Int) =
    given (x: Int) ->
        x + k
        |> Ashes.Text.fromInt
        |> f

let stageSelf (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "%"
            | [] -> "none"
    in
        let h =
            given (y) -> tag
        in
            let mk (k: Int) (y: Int) =
                given (x) ->
                    h(Ashes.Text.fromInt(x + k + y)) + "!"
            in mk(1))

let twoLambdas (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "^"
            | [] -> "none"
    in
        let h1 =
            given (y) -> tag + y
        in
            let h2 =
                given (y) -> y + tag
            in
                let mk (k: Int) (y: Int) =
                    given (x) ->
                        h1(Ashes.Text.fromInt(x)) + h2(Ashes.Text.fromInt(k + y))
                in mk(2))

let withList (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "&"
            | [] -> "none"
    in
        let ys = Ashes.Collection.List.reverse(xs)
        in
            let h =
                given (y) -> tag + y + renderList(ys)
            in
                let mk (k: Int) (y: Int) =
                    given (x) ->
                        x + k + y
                        |> Ashes.Text.fromInt
                        |> h
                in mk(3))

let viaApply (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "@"
            | [] -> "none"
    in
        let h =
            given (y) -> tag + y
        in apply(h)(4))

let usedInside (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "~"
            | [] -> "none"
    in
        let h =
            given (y) -> tag + y
        in
            let first = h("in")
            in
                let mk (k: Int) (y: Int) =
                    given (x) ->
                        h(Ashes.Text.fromInt(x + k + y)) + first
                in mk(5))

let fromPart (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let h =
            given (y) -> tag + y
        in
            let mk (k: Int) (y: Int) =
                given (x) ->
                    x + k + y
                    |> Ashes.Text.fromInt
                    |> h
            in mk(6))

let src (c: Str) (n: Int) = [c + Ashes.Text.fromInt(n), "t" + Ashes.Text.fromInt(n)]

let a =
    1
    |> src("a")
    |> stageSelf

let b =
    2
    |> src("b")
    |> twoLambdas

let c =
    3
    |> src("c")
    |> withList

let d =
    4
    |> src("d")
    |> viaApply

let e =
    5
    |> src("e")
    |> usedInside

let f =
    6
    |> src("f")
    |> fromPart

let ga = a(1)

let gb = b(1)

let gc = c(1)

let gf = f(1)

let count = churn(1000)([])

Ashes.IO.print(ga(1) + gb(2) + gc(3) + d(4) + e(5)(6) + gf(7) + ";" + ga(2) + gb(3) + ";" + Ashes.Text.fromInt(count))
