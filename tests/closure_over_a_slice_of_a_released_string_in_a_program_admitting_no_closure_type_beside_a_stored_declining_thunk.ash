// expect: 2345! 23456! 234567! 2345! 23456! 234567! 1413898 0,6,13,65000 used!
// A function returns a closure over a slice of its let-bound string, in a program none of whose
// function types may be counted data, since a list keeps the thunk's closures. Such a program was
// compiled as if no type had been judged, so nothing handed the closure an arena copy of the string
// and the string was left behind at every call. Loops of zero, one, two and many iterations call
// the closure at once, and a loop keeps the closures in a list that is read twice and after a
// thousand further strings are built. Beside a stored declining thunk.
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

let sliced (n: Int) =
    (let s =
        []
        |> build(n + 5)
        |> joinAll("")
    in
        let f = tailOf(s)
        in f)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let a = sliced(i % 4)
        in
            loop(i - 1)(acc + Ashes.Text.byteLength(a(Unit)))

let recursive keep (i: Int) (n: Int) acc =
    if i == n
    then acc
    else keep(i - 1)(n)(sliced(i) :: acc)

let recursive callAll fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(rest)(acc + f(Unit) + " ")

let kept = keep(2)(-1)([])

let many = keep(1000)(0)([])

let sizes n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

Ashes.IO.print(callAll(kept)("") + callAll(kept)("") + Ashes.Text.fromInt(""
|> callAll(many)
|> Ashes.Text.byteLength) + " " + sizes(0) + "," + sizes(1) + "," + sizes(2) + "," + sizes(10000) + " " + usedThunk(0))
