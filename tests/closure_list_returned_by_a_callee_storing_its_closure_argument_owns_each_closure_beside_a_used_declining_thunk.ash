// expect: used! 4k22#3p,;v71,;7c9#6p,;4k4#3p,5k4#4p,;26688;1000
// Callees store the closure they were handed in a list; each list is read after its argument's
// owner is gone and after 1,000 further allocations. Beside a used generic thunk.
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
            let own = Ashes.Text.fromInt(k + y) + "p"
            in
                given (x) -> Ashes.Text.fromInt(x + k + y) + tag + own
        in mk(1))

let one (f: Int -> Str) = [f]

let wrap (f: Int -> Str) (rest: List(Int -> Str)) = f :: rest

let fresh (n: Int) =
    (let src = ["k" + Ashes.Text.fromInt(n)]
    in
        let g = pair(src)
        in [g(2), g(3)])

let recursive grow (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else
        let g = pair(["l" + Ashes.Text.fromInt(n)])
        in
            acc
            |> wrap(g(n))
            |> grow(n - 1)

let recursive callAll (fs: List(Int -> Str)) =
    match fs with
        | [] -> ""
        | f :: rest -> f(1) + "," + callAll(rest)

let recursive count (fs: List(Int -> Str)) =
    match fs with
        | [] -> 0
        | f :: rest ->
            Ashes.Text.byteLength(f(1)) + count(rest)

let held (n: Int) =
    (let src = ["k" + Ashes.Text.fromInt(n)]
    in
        let g = pair(src)
        in
            2
            |> g
            |> one)

let local (n: Int) =
    (let s = "v" + Ashes.Text.fromInt(n)
    in
        one(given (x: Int) -> s + Ashes.Text.fromInt(x)))

let viaClosure (h: (Int -> Str) -> List(Int -> Str)) (n: Int) =
    (let g = pair(["c" + Ashes.Text.fromInt(n)])
    in
        5
        |> g
        |> h)

let a = held(22)

let b = local(7)

let c = viaClosure(one)(9)

let d = fresh(4)

let e = grow(2000)([])

let noise = churn(1000)([])

Ashes.IO.print(callAll(a) + ";" + callAll(b) + ";" + callAll(c) + ";" + callAll(d) + ";" + Ashes.Text.fromInt(count(e)) + ";" + Ashes.Text.fromInt(noise))
