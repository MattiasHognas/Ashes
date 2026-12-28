// expect: <1-item>1-item1000
// A function returns, in a pair, the counted closure its let-bound list holds; the let's tuple
// result takes its own references (a retain of each counted element) and the list is released at
// the let's end. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let tagOf (xs: List(Str)) =
    match xs with
        | h :: _ -> h + "%"
        | [] -> "none"

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) + "-item" :: acc)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mkCounted (n: Int) =
    (let ys = build(n)([])
    in
        given (u: Str) -> joinAll(u)(ys))

let recursive stages (n: Int) (acc: List(Str -> Str)) =
    if n == 0
    then acc
    else stages(n - 1)(mkCounted(n) :: acc)

let firstOf (gs: List(Str -> Str)) =
    match gs with
        | g :: _ -> g
        | [] ->
            given (x) -> "none"

let elementPair (n: Int) =
    (let gs = stages(n)([])
    in (firstOf(gs), firstOf(gs)))

let p = elementPair(2)

let s =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])

match p with
    | (f, g) -> Ashes.IO.print(f("<") + g(">") + Ashes.Text.fromInt(s))
