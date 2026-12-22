// expect: used!4s11#3p5s11#4p5s11#3p;3b12#3b12#3p4b12#;4l13#3p,5l13#4p,;0,18,36,1800000;1000
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be, and the stages below build arena closures.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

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

let plain (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        given (k: Int) ->
            given (x: Int) -> Ashes.Text.fromInt(x + k) + tag)

let keepTwo (n: Int) =
    (let src = ["s" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pair(src)
        in (g(2), g(3)))

let keepBoth (n: Int) =
    (let src = ["b" + Ashes.Text.fromInt(n), "t"]
    in
        let g = plain(src)
        in (g(1), g(2)(1) + "3p", g(2)))

let keepList (n: Int) =
    (let src = ["l" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pair(src)
        in [g(2), g(3)])

let show2 (p: (Int -> Str, Int -> Str)) =
    match p with
        | (f, g) -> f(1) + g(1) + f(2)

let show3 (p: (Int -> Str, Str, Int -> Str)) =
    match p with
        | (f, s, g) -> f(2) + s + g(2)

let recursive callAll (fs: List(Int -> Str)) =
    match fs with
        | [] -> ""
        | f :: rest -> f(1) + "," + callAll(rest)

let recursive collect (n: Int) (acc: List((Int -> Str, Int -> Str))) =
    if n == 0
    then acc
    else collect(n - 1)(keepTwo(n % 10) :: acc)

let recursive measure (ps: List((Int -> Str, Int -> Str))) (total: Int) =
    match ps with
        | [] -> total
        | (f, g) :: rest ->
            measure(rest)(total + Ashes.Text.length(f(1) + g(1)) + Ashes.Text.length(f(2)))

let kept (n: Int) =
    (let ps = collect(n)([])
    in
        let count = churn(1000)([])
        in measure(ps)(count - 1000))

let a = keepTwo(11)

let b = keepBoth(12)

let c = keepList(13)

let k0 = kept(0)

let k1 = kept(1)

let k2 = kept(2)

let k3 = kept(100000)

let count = churn(1000)([])

Ashes.IO.print(usedThunk(0) + show2(a) + ";" + show3(b) + ";" + callAll(c) + ";" + Ashes.Text.fromInt(k0) + "," + Ashes.Text.fromInt(k1) + "," + Ashes.Text.fromInt(k2) + "," + Ashes.Text.fromInt(k3) + ";" + Ashes.Text.fromInt(count))
