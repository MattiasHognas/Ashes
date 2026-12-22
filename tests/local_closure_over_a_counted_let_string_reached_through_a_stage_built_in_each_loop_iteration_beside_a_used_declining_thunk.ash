// expect: c1%2c2%4c3%61000001000
// A stage over a local closure over a counted let string is built and applied in each of 100,000
// loop iterations and the closures are kept in a list; each let string is released at its scope's
// end. Beside a used declining thunk.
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

let stage (xs: List(Str)) =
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
            in mk(1))

let recursive many (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else many(n - 1)(stage(["c" + Ashes.Text.fromInt(n)])(n) :: acc)

let recursive callAll (fs: List(Int -> Str)) (i: Int) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest ->
            callAll(rest)(i + 1)(if i < 3
            then acc + f(i)
            else acc)

let fs = many(100000)([])

let s =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])

Ashes.IO.print(callAll(fs)(0)("") + Ashes.Text.fromInt(Ashes.Collection.List.length(fs)) + Ashes.Text.fromInt(s))
