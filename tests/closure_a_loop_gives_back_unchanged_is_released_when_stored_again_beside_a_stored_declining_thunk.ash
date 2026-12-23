// expect: z9?12 z9?12 z1?12 | z9?12 z9?12 z1?12 | 1000 0,5,10,50833 6083 used!
// A loop over a closure returns the closure it was given when it runs no iteration. The closure is
// handed to it as an arena copy, comes back on the counted heap running the copy's code, and is
// stored in a list, which copies it into the arena again: the copier did not know the code and left
// the counted closure behind. The closure goes through the loop once and twice, is stored in a list
// literal, is called at once in a loop of zero, one, two and many iterations, and is kept by a loop
// in a list read after a thousand further allocations. Beside a stored declining thunk.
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

let overString (g: Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g + k + joinAll("")(ys))

let single (i: Int) = overString("z" + Ashes.Text.fromInt(i))

let recursive wrapped (i: Int) (f: Str -> Str) =
    if i <= 0
    then f
    else
        i
        |> single
        |> wrapped(i - 1)

let recursive callAll fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(rest)(acc + f("?") + " ")

let stored =
    [9
    |> single
    |> wrapped(0), 9
    |> single
    |> wrapped(0)
    |> wrapped(0), 9
    |> single
    |> wrapped(2)]

let callFirst fs =
    match fs with
        | f :: _ -> f("?")
        | [] -> "none"

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.byteLength(callFirst([i % 12
        |> single
        |> wrapped(i % 2)])))

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(wrapped(i % 2)(single(i % 12)) :: acc)

let many = keep(1000)([])

let count =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let sizes n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

Ashes.IO.print(callAll(stored)("") + "| " + callAll(stored)("") + "| " + Ashes.Text.fromInt(count) + " " + sizes(0) + "," + sizes(1) + "," + sizes(2) + "," + sizes(10000) + " " + Ashes.Text.fromInt(""
|> callAll(many)
|> Ashes.Text.byteLength) + " " + usedThunk(0))
