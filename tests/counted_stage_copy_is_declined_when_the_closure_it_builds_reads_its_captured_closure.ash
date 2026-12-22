// expect: h11%4h11%5h11%5;k12&4k12&5k12&5;4c13#3p5c13#4p5c13#3p;c14%4c14%5c14%5;v15&4v15&5v15&5;w16%4w16%5w16%5;x17&4x17&5x17&5;s1&6s1&7s1&7;1000
// A function returns a curry stage that captured a local closure reading a let string; the closure
// that stage builds reads the captured closure through the stage's environment. The stage is
// bound, applied twice and released (by a let, a callee, a list), and the closures it built are
// read after 1,000 further allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let pair (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let mk (k: Int) (y: Int) =
            let own = Ashes.Text.fromInt(k + y) + "p"
            in
                given (x) -> Ashes.Text.fromInt(x + k + y) + tag + own
        in mk(1))

let pairH (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "%"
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
            in mk(1))

let mkTop (h: Str -> Str) (k: Int) (y: Int) =
    given (x) ->
        x + k + y
        |> Ashes.Text.fromInt
        |> h

let pairT (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "&"
            | [] -> "none"
    in
        let h =
            given (y) -> tag + y
        in mkTop(h)(1))

let keepTwoH (n: Int) =
    (let src = ["h" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pairH(src)
        in (g(2), g(3)))

let keepTwoT (n: Int) =
    (let src = ["k" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pairT(src)
        in (g(2), g(3)))

let chosen (b: Bool) (n: Int) =
    (let src = ["c" + Ashes.Text.fromInt(n)]
    in
        let g =
            if b
            then pair(src)
            else pairH(src)
        in (g(2), g(3)))

let apply2 (g: Int -> Int -> Str) = (g(2), g(3))

let viaCallee (n: Int) =
    ["v" + Ashes.Text.fromInt(n), "t"]
    |> pairT
    |> apply2

let viaCalleeH (n: Int) =
    ["w" + Ashes.Text.fromInt(n), "t"]
    |> pairH
    |> apply2

let firstOf (gs: List(Int -> Int -> Str)) (n: Int) =
    match gs with
        | g :: _ -> g(n)
        | [] ->
            given (x) -> "none"

let viaList (n: Int) =
    (let gs = [pairT(["x" + Ashes.Text.fromInt(n)]), pairH(["y" + Ashes.Text.fromInt(n)]), pair(["z" + Ashes.Text.fromInt(n)])]
    in (firstOf(gs)(2), firstOf(gs)(3)))

let recursive stages (n: Int) (acc: List(Int -> Int -> Str)) =
    if n == 0
    then acc
    else stages(n - 1)(pairT(["s" + Ashes.Text.fromInt(n)]) :: pairH(["r" + Ashes.Text.fromInt(n)]) :: acc)

let viaLoop (n: Int) =
    (let gs = stages(n)([])
    in (firstOf(gs)(4), firstOf(gs)(5)))

let show2 (p: (Int -> Str, Int -> Str)) =
    match p with
        | (f, g) -> f(1) + g(1) + f(2)

let a = keepTwoH(11)

let b = keepTwoT(12)

let c = chosen(true)(13)

let d = chosen(false)(14)

let e = viaCallee(15)

let f = viaCalleeH(16)

let g = viaList(17)

let h = viaLoop(3)

let count = churn(1000)([])

Ashes.IO.print(show2(a) + ";" + show2(b) + ";" + show2(c) + ";" + show2(d) + ";" + show2(e) + ";" + show2(f) + ";" + show2(g) + ";" + show2(h) + ";" + Ashes.Text.fromInt(count))
