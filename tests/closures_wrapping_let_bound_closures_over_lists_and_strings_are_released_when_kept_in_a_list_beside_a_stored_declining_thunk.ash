// expect: used!0none,551l1w2s1w3o1$p4n1$n135k1$o,2597161l1w2s1w3o1$p4n1$n135k1$o;0,35,123823
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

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

let single (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "$"
            | [] -> "none"
    in
        given (x: Int) -> Ashes.Text.fromInt(x) + tag)

let wrap (f: Int -> Str) (suffix: Str) =
    given (x: Int) -> f(x) + suffix

let recursive callAll (fs: List(Int -> Str)) (total: Int) =
    match fs with
        | [] -> total
        | f :: rest ->
            callAll(rest)(total + Ashes.Text.length(f(1)) + Ashes.Text.length(f(22)))

let recursive firstOf (fs: List(Int -> Str)) =
    match fs with
        | [] -> "none"
        | f :: [] -> f(7)
        | _ :: rest -> firstOf(rest)

let headOf (xs: List(Str)) =
    match xs with
        | h :: _ -> h
        | [] -> "none"

let wrap3 (f: Int -> Str) (names: List(Str)) (suffix: Str) =
    given (x: Int) -> f(x) + headOf(names) + suffix

let literalOverList (n: Int) =
    (let src = ["l" + Ashes.Text.fromInt(n), "t"]
    in
        let g =
            given (x: Int) -> Ashes.Text.fromInt(x) + headOf(src)
        in wrap(g)("w"))

let literalOverString (n: Int) =
    (let s = "s" + Ashes.Text.fromInt(n)
    in
        let g =
            given (x: Int) -> Ashes.Text.fromInt(x) + s
        in wrap(g)("w"))

let viaParam (g: Int -> Str) = wrap(g)("p")

let outer (n: Int) =
    (let g = single(["o" + Ashes.Text.fromInt(n)])
    in viaParam(g))

let both (n: Int) =
    (let src = ["b" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in
            let h = wrap(g)("1")
            in (h(n) + g(n), wrap(g)("2")))

let withList (n: Int) =
    (let src = ["n" + Ashes.Text.fromInt(n), "t"]
    in
        let g = single(src)
        in wrap3(g)(src)("3"))

let chosen (n: Int) =
    (let g = single(["c" + Ashes.Text.fromInt(n)])
    in
        let k = single(["k" + Ashes.Text.fromInt(n)])
        in
            if n % 2 == 0
            then wrap(g)("e")
            else wrap(k)("o"))

let usedAfter (n: Int) =
    (let g = single(["u" + Ashes.Text.fromInt(n)])
    in
        let h = wrap(g)("a")
        in
            let count = churn(1000)([])
            in h(count) + g(n))

let recursive collect (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(literalOverList(n) :: literalOverString(n) :: outer(n) :: withList(n) :: chosen(n) :: acc)

let lastOf (fs: List(Int -> Str)) =
    match fs with
        | [] -> "none"
        | a :: b :: c :: d :: e :: _ -> a(1) + b(2) + c(3) + d(4) + e(5)
        | f :: _ -> f(2)

let recursive round (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match both(n) with
            | (s, f) ->
                round(n - 1)(acc + Ashes.Text.byteLength(s) + Ashes.Text.byteLength(f(n)) + Ashes.Text.byteLength(usedAfter(n)) + Ashes.Text.byteLength(literalOverList(n)(3)) + Ashes.Text.byteLength(chosen(n)(4)))

let kept (n: Int) =
    (let fs = collect(n)([])
    in
        let count = churn(1000)([])
        in
            Ashes.Text.fromInt(callAll(fs)(count - 1000)) + lastOf(fs))

Ashes.IO.print(usedThunk(0) + kept(0) + "," + kept(1) + "," + kept(3000) + ";" + Ashes.Text.fromInt(round(0)(0)) + "," + Ashes.Text.fromInt(round(1)(0)) + "," + Ashes.Text.fromInt(round(2000)(0)))
