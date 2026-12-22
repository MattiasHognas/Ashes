// expect: used!2s11#a2s11#b3s11#a;3w12#4w12#4w12#;2z13#c3z13#3z13#c;0,41,82,4100000;1000
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be, and the closures below are arena closures.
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
        let mk (k: Int) (y: Int) = Ashes.Text.fromInt(k + y) + tag
        in mk(1))

let wrap (f: Int -> Str) (suffix: Str) =
    given (x: Int) -> f(x) + suffix

let wrapStage (f: Int -> Str) =
    given (k: Int) ->
        given (x: Int) -> f(x + k)

let keepWrapped (n: Int) =
    (let src = ["s" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pair(src)
        in (wrap(g)("a"), wrap(g)("b")))

let keepStaged (n: Int) =
    (let src = ["w" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pair(src)
        in
            let st = wrapStage(g)
            in (st(1), st(2)))

let keepCaptured (n: Int) =
    (let src = ["z" + Ashes.Text.fromInt(n), "t"]
    in
        let g = pair(src)
        in
            (given (x: Int) -> g(x) + "c", given (x: Int) -> g(x + 1)))

let show2 (p: (Int -> Str, Int -> Str)) =
    match p with
        | (f, g) -> f(1) + g(1) + f(2)

let recursive collect (n: Int) (acc: List((Int -> Str, Int -> Str))) =
    if n == 0
    then acc
    else collect(n - 1)(keepWrapped(n % 10) :: keepStaged(n % 10) :: keepCaptured(n % 10) :: acc)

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

let a = keepWrapped(11)

let b = keepStaged(12)

let c = keepCaptured(13)

let k0 = kept(0)

let k1 = kept(1)

let k2 = kept(2)

let k3 = kept(100000)

let count = churn(1000)([])

Ashes.IO.print(usedThunk(0) + show2(a) + ";" + show2(b) + ";" + show2(c) + ";" + Ashes.Text.fromInt(k0) + "," + Ashes.Text.fromInt(k1) + "," + Ashes.Text.fromInt(k2) + "," + Ashes.Text.fromInt(k3) + ";" + Ashes.Text.fromInt(count))
