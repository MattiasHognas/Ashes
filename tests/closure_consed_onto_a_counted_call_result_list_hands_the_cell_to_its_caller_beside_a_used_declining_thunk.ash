// expect: used! 13;14;t,3b1#,4b2#,5b3#,;3b1#,4b2#,5b3#,;6h2#,3b1#,4b2#,;3;m3b1#,4b2#,;1000
// A function conses a closure onto a call result it owns; each caller takes the counted cell over, and
// the lists are read after 1,000 further allocations. Beside a used generic thunk.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let pair (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let mk (k: Int) (y: Int) =
            given (x) -> Ashes.Text.fromInt(x + k + y) + tag
        in mk(1))

let recursive build (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else
        let g = pair(["b" + Ashes.Text.fromInt(n)])
        in build(n - 1)(g(n) :: acc)

let fresh (n: Int) = build(n)([])

let pre (f: Int -> Str) (n: Int) = f :: fresh(n)

let ident (xs: List(Int -> Str)) = xs

let preI (f: Int -> Str) (xs: List(Int -> Str)) = f :: ident(xs)

let preP (f: Int -> Str) (xs: List(Int -> Str)) = f :: xs

let recursive grow (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else
        acc
        |> preI(given (x: Int) -> "q")
        |> grow(n - 1)

let recursive count (fs: List(Int -> Str)) =
    match fs with
        | [] -> 0
        | f :: rest ->
            Ashes.Text.byteLength(f(1)) + count(rest)

let recursive callAll (fs: List(Int -> Str)) =
    match fs with
        | [] -> ""
        | f :: rest -> f(1) + "," + callAll(rest)

let held (n: Int) =
    (let g = pair(["h" + Ashes.Text.fromInt(n)])
    in
        pre(g(4))(n))

let shared = fresh(3)

let useB (n: Int) =
    (let b =
        preI(given (x: Int) -> "s" + Ashes.Text.fromInt(n))(shared)
    in count(b))

let a =
    pre(given (x: Int) -> "p")(3)

let nb = useB(2)

let c =
    preP(given (x: Int) -> "t")(shared)

let d = held(2)

let e = grow(3)([])

let viaMatch =
    match pre(given (x: Int) -> "m")(2) with
        | [] -> "empty"
        | f :: rest -> f(0) + callAll(rest)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(count(a)) + ";" + Ashes.Text.fromInt(nb) + ";" + callAll(c) + ";" + callAll(shared) + ";" + callAll(d) + ";" + Ashes.Text.fromInt(count(e)) + ";" + viaMatch + ";" + Ashes.Text.fromInt(noise))
