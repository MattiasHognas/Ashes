// expect: b2%7b2%51000
// A local closure over a counted let string is reached by the function's result only through the
// stage of a local function capturing it; the stage copy is declined, so the closure stays in the
// arena with an arena copy of the string, and the let string is released at its scope's end.
// Beside a used declining thunk.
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

let inPair (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let h =
            given (y) -> tag + y
        in
            let mk (k: Int) (y: Int) =
                given (x) ->
                    x + k + y
                    |> Ashes.Text.fromInt
                    |> h
            in (mk(1), 5))

let p = inPair(["b" + Ashes.Text.fromInt(2)])

let s =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])

match p with
    | (g, n) -> Ashes.IO.print(g(n)(1) + g(2)(2) + Ashes.Text.fromInt(s))
