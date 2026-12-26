// expect: 23456x!23456123456!712345678910111213!234567!234567!91234567891011121314!2345678x!234567812345678!1123456789101112131415! 23456x!23456123456!712345678910111213!234567!234567!91234567891011121314!2345678x!234567812345678!1123456789101112131415! 4968951 1000 0,38,73,370000 used!
// A function returns, by a condition, a closure over a slice of its let-bound string or one over a
// slice of a string built from it: joined to a suffix, joined by a function, or its length rendered.
// The let of the second closure names the owner, so the owner was kept as if the result viewed its
// bytes, once per call. The built string holds its own bytes and the owner is released. Loops of
// zero, one, two and many iterations call the closures at once, and a loop keeps them in a list that
// is read after a thousand further allocations. Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let tailOf (s: Str) =
    (let rest =
        match Ashes.Text.unconsText(s) with
            | Some((_, r)) -> r
            | None -> "none"
    in
        given (u: Unit) -> rest + "!")

let suffixed (n: Int) =
    (let s =
        []
        |> build(n + 5)
        |> joinAll("")
    in
        let f = tailOf(s)
        in
            let g = tailOf(s + "x")
            in
                if n % 2 == 0
                then f
                else g)

let joined (n: Int) =
    (let s =
        []
        |> build(n + 5)
        |> joinAll("")
    in
        let f = tailOf(s)
        in
            let g =
                [s, s]
                |> joinAll("")
                |> tailOf
            in
                if n % 2 == 0
                then f
                else g)

let rendered (n: Int) =
    (let s =
        []
        |> build(n + 12)
        |> joinAll("")
    in
        let g =
            tailOf(Ashes.Text.fromInt(Ashes.Text.byteLength(s)) + s)
        in g)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let a = suffixed(i % 4)
        in
            let b = joined(i % 4)
            in
                let c = rendered(i % 4)
                in
                    loop(i - 1)(acc + Ashes.Text.byteLength(a(Unit)) + Ashes.Text.byteLength(b(Unit)) + Ashes.Text.byteLength(c(Unit)))

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(suffixed(i) :: joined(i) :: rendered(i) :: acc)

let recursive callAll fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(rest)(acc + f(Unit))

let kept = keep(3)([])

let many = keep(1000)([])

let count =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let sizes n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

Ashes.IO.print(callAll(kept)("") + " " + callAll(kept)("") + " " + Ashes.Text.fromInt(""
|> callAll(many)
|> Ashes.Text.byteLength) + " " + Ashes.Text.fromInt(count) + " " + sizes(0) + "," + sizes(1) + "," + sizes(2) + "," + sizes(10000) + " " + usedThunk(0))
