// expect: 100000<1-item1000
// A function returns the counted closure its let-bound list holds, in each of 100,000 loop
// iterations; the result is retained and each list released at its let's end. Beside a used
// declining thunk.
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

let elementOut (n: Int) =
    (let gs = stages(n)([])
    in firstOf(gs))

let recursive keep (i: Int) (acc: List(Str -> Str)) =
    if i == 0
    then acc
    else keep(i - 1)(elementOut(2) :: acc)

let fs = keep(100000)([])

let s =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(fs)) + firstOf(fs)("<") + Ashes.Text.fromInt(s))
