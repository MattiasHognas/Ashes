// expect: 4d4#3p5d4#4p5d4#3p;4s11#3p5s11#4p5s11#3p;h12%4h12%5h12%5;4q13&1q13&1q13&2q13&;7w14#2p8w14#2p;4l15#3p5l15#4p5l15#3p;<v-long-enough-16/head-long-enough-16/a16/>v-long-enough-16/head-long-enough-16/b/=v-long-enough-16/head-long-enough-16/a16/;4c17#3p5c17#4p5c17#3pc18%4c18%5c18%5;10i19#3p12i19#4p;j20b<j20c20>j20b=;50;3l1#2p,4l1#3p,4l2#3p,5l2#4p,5l3#4p,6l3#5p,;<v-long-enough-1/head-long-enough-1/a/|<v-long-enough-1/head-long-enough-1/b/|<v-long-enough-2/head-long-enough-2/a/|<v-long-enough-2/head-long-enough-2/b/|;4k22#3p,5k22#4p,4k22#3p,;1000
// A let names the stage a function call returns and applies it more than once; each closure the
// stage builds is kept (in a tuple, a list a loop builds, a callee's list, at top level) while the
// stage and the list it read are released, and read after 1,000 further allocations. Beside them:
// a stage whose closures read a captured local closure, one that returns a shared closure, a stage
// chosen by a branch, one captured by a lambda, and plain curried partial applications.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let join3 (a: Str) (b: Str) (c: Str) = a + b + c

let sum3 (a: Int) (b: Int) (c: Int) = a + b + c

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

let pairS (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "&"
            | [] -> "none"
    in
        let shared =
            given (x) -> Ashes.Text.fromInt(x) + tag
        in
            let mk (k: Int) (y: Int) =
                if y > 2
                then shared
                else
                    given (x) -> Ashes.Text.fromInt(x + k + y) + tag
            in mk(1))

let recursive renderList (xs: List(Str)) =
    match xs with
        | [] -> ""
        | s :: rest -> s + "/" + renderList(rest)

let makeCases (n: Int) = ["head-long-enough-" + Ashes.Text.fromInt(n), "v-long-enough-" + Ashes.Text.fromInt(n)]

let renderer (cases: List(Str)) (environment: List(Str)) =
    (let expanded =
        Ashes.Collection.List.append(Ashes.Collection.List.reverse(cases))(environment)
    in
        given (prefix) -> prefix + renderList(expanded))

let keepTwo (n: Int) =
    (let src = ["s" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pair(src)
        in (g(2), g(3)))

let keepTwoH (n: Int) =
    (let src = ["h" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pairH(src)
        in (g(2), g(3)))

let keepThreeS (n: Int) =
    (let src = ["q" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pairS(src)
        in (g(2), g(3), g(4)))

let shadowed (n: Int) =
    (let src = ["w" + Ashes.Text.fromInt(n)]
    in
        let g = pair(src)
        in
            let g = g(1)
            in g(5) + g(6))

let viaLambda (n: Int) =
    (let src = ["l" + Ashes.Text.fromInt(n)]
    in
        let g = pair(src)
        in
            let ap =
                given (m) -> g(m)
            in (ap(2), ap(3)))

let staged (n: Int) =
    (let stage =
        n
        |> makeCases
        |> renderer
    in (stage(["a" + Ashes.Text.fromInt(n)]), stage(["b"])))

let chosen (b: Bool) (n: Int) =
    (let src = ["c" + Ashes.Text.fromInt(n)]
    in
        let g =
            if b
            then pair(src)
            else pairH(src)
        in (g(2), g(3)))

let applied (n: Int) =
    (let src = ["i" + Ashes.Text.fromInt(n)]
    in
        let g = pair(src)
        in g(2)(7) + g(3)(8))

let joined (n: Int) =
    (let j = join3("j" + Ashes.Text.fromInt(n))
    in (j("b"), j("c" + Ashes.Text.fromInt(n))))

let summed (n: Int) =
    (let s = sum3(n)
    in (s(2), s(3)))

let recursive collect (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else
        let g = pair(["l" + Ashes.Text.fromInt(n)])
        in collect(n - 1)(g(n) :: g(n + 1) :: acc)

let recursive collectStaged (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> renderer
        in collectStaged(n - 1)(stage(["a"]) :: stage(["b"]) :: acc)

let recursive callAll (fs: List(Int -> Str)) =
    match fs with
        | [] -> ""
        | f :: rest -> f(1) + "," + callAll(rest)

let recursive callAllStr fs =
    match fs with
        | [] -> ""
        | f :: rest -> f("<") + "|" + callAllStr(rest)

let holder (f: Int -> Str) (g: Int -> Str) = [f, g, f]

let held (n: Int) =
    (let src = ["k" + Ashes.Text.fromInt(n)]
    in
        let g = pair(src)
        in
            3
            |> g
            |> holder(g(2)))

let top = pair(["d" + Ashes.Text.fromInt(4)])

let top2 = top(2)

let top3 = top(3)

let show2 (p: (Int -> Str, Int -> Str)) =
    match p with
        | (f, g) -> f(1) + g(1) + f(2)

let show3 (p: (Int -> Str, Int -> Str, Int -> Str)) =
    match p with
        | (f, g, h) -> f(1) + g(1) + h(1) + g(2)

let showS (p: (Str -> Str, Str -> Str)) =
    match p with
        | (f, g) -> f("<") + g(">") + f("=")

let showI (p: (Int -> Int, Int -> Int)) =
    match p with
        | (f, g) -> Ashes.Text.fromInt(f(1) + g(2))

let a = keepTwo(11)

let b = keepTwoH(12)

let c = keepThreeS(13)

let d1 = shadowed(14)

let e = viaLambda(15)

let f = staged(16)

let g = chosen(true)(17)

let g2 = chosen(false)(18)

let h1 = applied(19)

let i = joined(20)

let k = summed(21)

let fs = collect(3)([])

let ss = collectStaged(2)([])

let hs = held(22)

let count = churn(1000)([])

Ashes.IO.print(top2(1) + top3(1) + top2(2) + ";" + show2(a) + ";" + show2(b) + ";" + show3(c) + ";" + d1 + ";" + show2(e) + ";" + showS(f) + ";" + show2(g) + show2(g2) + ";" + h1 + ";" + showS(i) + ";" + showI(k) + ";" + callAll(fs) + ";" + callAllStr(ss) + ";" + callAll(hs) + ";" + Ashes.Text.fromInt(count))
