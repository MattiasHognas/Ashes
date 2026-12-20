// A closure parameter the closure's result reaches only as the head of a cell built for a call stays
// borrowed; the results are read after 1,000 further allocations.
// expect: a1,item1,item2,|b2,item1,item2,|0
let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("item" + Ashes.Text.fromInt(n) :: acc)

let keep (xs: List(Str)) = xs

let recursive joinAll (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | h :: t -> joinAll(t)(acc + h + ",")

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let thunk f x =
    given (_u) -> f(x)

let mkMaybe (n: Int) =
    (let ys = build(n)([])
    in
        Some(given (name: Str) -> keep(name :: ys)))

let apply (s: Str) =
    match mkMaybe(2) with
        | Some(g) -> g(s)
        | None -> []

let firstOf (t: (Str, Int)) =
    match t with
        | (s, _) -> s

let a =
    ("a" + Ashes.Text.fromInt(1), 1)
    |> firstOf
    |> apply

let b = apply("b" + Ashes.Text.fromInt(2))

let spent = noise(1000)(0)

Ashes.IO.print(joinAll(a)("") + "|" + joinAll(b)("") + "|" + Ashes.Text.fromInt(spent - spent))
