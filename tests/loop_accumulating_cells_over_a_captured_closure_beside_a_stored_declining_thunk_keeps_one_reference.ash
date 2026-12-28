// expect: used! 0 0 0 0 | 5 10 5 5 | 11 16 10 10 | 125 218 125 10
// A loop conses records, options and pairs holding a closure it captured, or the closure itself,
// onto an accumulator, beside a stored thunk whose label declines every function type: the
// accumulator stays in the arena, and its cells release nothing. The closure is a top-level one, or
// one local to a function whose result outlives it. 0, 1, 2 and 25 rounds, results held together.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + count(xs)(0))

let shared = mk(4)

type Box =
    | Box(List(Str), Int -> Int)
    | Pair(Int -> Int, Maybe(Int -> Int))

let boxSize b =
    match b with
        | Box(ns, r) ->
            0
            |> count(ns)
            |> r
        | Pair(f, Some(g)) -> f(1) + g(2)
        | Pair(f, None) -> f(3)

let recursive boxes (i: Int) acc =
    if i <= 0
    then acc
    else
        let names = build(i % 3)([])
        in boxes(i - 1)(Box(names)(shared) :: acc)

let recursive bare (i: Int) (acc: List(Int -> Int)) =
    if i <= 0
    then acc
    else bare(i - 1)(shared :: acc)

let local (n: Int) (k: Int) =
    (let own = mk(k)
    in
        let recursive go (i: Int) acc =
            if i <= 0
            then acc
            else
                if i % 3 == 0
                then go(i - 1)(Pair(own)(Some(shared)) :: acc)
                else
                    if i % 3 == 1
                    then go(i - 1)(Pair(shared)(Some(own)) :: acc)
                    else go(i - 1)(Pair(own)(None) :: acc)
        in go(n)([]))

let recursive restarted (i: Int) (n: Int) (acc: List(Int -> Int)) =
    if i == n
    then acc
    else
        if i % 4 == 3
        then restarted(i + 1)(n)([shared])
        else restarted(i + 1)(n)(shared :: acc)

let recursive totalBoxes bs (acc: Int) =
    match bs with
        | [] -> acc
        | b :: rest -> totalBoxes(rest)(acc + boxSize(b))

let recursive totalBare (fs: List(Int -> Int)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> totalBare(rest)(acc + f(1))

let line (n: Int) =
    (let first = boxes(n)([])
    in
        let second = local(n)(3)
        in
            let churned =
                count(build(50)([]))(0)
            in
                Ashes.Text.fromInt(totalBoxes(first)(0)) + " " + Ashes.Text.fromInt(totalBoxes(second)(0)) + " " + Ashes.Text.fromInt(totalBare(bare(n)([]))(0)) + " " + Ashes.Text.fromInt(totalBare(restarted(0)(n)([]))(churned - 50)))

Ashes.IO.print(usedThunk(Unit) + " " + line(0) + " | " + line(1) + " | " + line(2) + " | " + line(25))
