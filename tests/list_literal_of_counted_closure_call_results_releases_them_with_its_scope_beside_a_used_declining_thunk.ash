// expect: used! 2 3-x|2-x|1-x|! 2-x|1-x|? 1000 300000
// A list literal's arena cells hold closures calls returned on the reference-counted heap
// (`[mk(n), mk(n + 1)]`): each is kept by the literal's scope and released at its end. The list is
// counted, returned, and passed to a callee keeping its head, each closure called after 1,000
// further allocations, and made in a loop.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build n =
    match n with
        | 0 -> []
        | _ -> Ashes.Text.fromInt(n) + "-x" :: build(n - 1)

let recursive renderAll xs =
    match xs with
        | [] -> ""
        | t :: rest -> t + "|" + renderAll(rest)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk n =
    (let trees = build(n)
    in
        given (k) -> renderAll(trees) + k)

let count n =
    (let fs = [mk(n), mk(n + 1)]
    in Ashes.Collection.List.length(fs))

let mkList n = [mk(n)]

let first xs =
    match xs with
        | f :: _ -> Some(f)
        | [] -> None

let kept n = first([mk(n)])

let callFirst xs =
    match xs with
        | f :: _ ->
            "!"
            |> f
            |> Ashes.Text.byteLength
        | [] -> 0

let recursive loop i acc =
    match i with
        | 0 -> acc
        | _ -> loop(i - 1)(acc + callFirst([mk(1)]) - 3 + Ashes.Collection.List.length([mk(1)]))

let returned = mkList(3)

let o = kept(2)

let noise = churn(1000)([])

let r =
    match returned with
        | f :: _ -> f("!")
        | [] -> "none"

let k =
    match o with
        | Some(f) -> f("?")
        | None -> "none"

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(count(2)) + " " + r + " " + k + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(loop(100000)(0)))
