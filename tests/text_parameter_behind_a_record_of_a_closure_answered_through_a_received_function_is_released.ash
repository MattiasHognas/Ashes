// expect: 1589 pbcdabcdef1ab12abcdef1qkq3 1032 2
// A function answers a record of closures and texts around its own text parameter, which it reached
// through a function a loop received. The parameter's text belongs to what the function hands its
// caller beside the record: it is released with the records of the loop, whether they go into a
// list, replace the loop's state or are read at once.
type Box =
    | name: Str
    | go: Int -> Int

type Pair2 =
    | first: Str
    | inner: Box
    | again: Str

let trimmed (h: Str) =
    Box(name = Ashes.Text.substring(h)(1)(3), go = given (n) -> n + Ashes.Text.length(h))

let trimmedPair (h: Str) = Pair2(first = "p", inner = trimmed(h), again = h)

let other (h: Str) =
    Pair2(first = h, inner = Box(name = "k", go = given (n) -> n), again = "q")

let recursive sizes (xs: List(Pair2)) (n: Int) =
    match xs with
        | [] -> n
        | Pair2 { first = a, inner = Box { name = m, go = r }, again = c } :: rest -> sizes(rest)(n + r(1) + Ashes.Text.byteLength(a + m + c))

let recursive keep (f: Str -> Pair2) (n: Int) (p: Pair2) =
    if n == 0
    then p
    else
        "abcdef" + Ashes.Text.fromInt(n) + Ashes.Text.substring(p.again)(0)(2)
        |> f
        |> keep(f)(n - 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let show (p: Pair2) =
    match p with
        | Pair2 { first = a, inner = Box { name = m, go = r }, again = c } ->
            a + m + c + Ashes.Text.fromInt(r(3))

let recursive viaClosure (f: Str -> Pair2) (g: Str -> Pair2) (n: Int) acc =
    if n == 0
    then acc
    else viaClosure(g)(f)(n - 1)(f("abcdef" + Ashes.Text.fromInt(n)) :: acc)

let recursive once (f: Str -> Pair2) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else once(f)(n - 1)(acc + sizes([f("abcdef" + Ashes.Text.fromInt(n))])(0))

let listed (n: Int) =
    sizes(viaClosure(trimmedPair)(other)(n)([]))(0)

let states (n: Int) =
    (let a =
        "seed"
        |> other
        |> keep(trimmedPair)(n)
    in
        let b =
            "seedseed"
            |> trimmedPair
            |> keep(other)(n)
        in
            if churn(100)([]) == 100
            then show(a) + show(b)
            else "")

let atOnce (n: Int) = once(trimmedPair)(n)(0)

Ashes.IO.print(Ashes.Text.fromInt(listed(100)) + " " + states(100) + " " + Ashes.Text.fromInt(atOnce(50)) + " " + Ashes.Text.fromInt(listed(0) + 2))
