// expect: used! 3 6 1000
// The declining helper is used: called once, its result printed before the rest.
// A tree's values are collected by a non-tail self call that is handed the accumulator, which is
// the empty list at the first call and whose type is unresolved where the argument is retained:
// the retain skips the empty list. The values are read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Tree =
    | Leaf
    | Node(Tree, Int, Str, Tree)

let recursive values t acc =
    match t with
        | Leaf -> acc
        | Node(l, key, value, r) -> values(l)(value :: values(r)(acc))

let recursive sumLen xs t =
    match xs with
        | [] -> t
        | x :: rest -> sumLen(rest)(t + Ashes.Text.byteLength(x))

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let v =
    values(Leaf
    |> Node(Leaf)(3)("cc")
    |> Node(Node(Leaf)(1)("a" + Ashes.Text.fromInt(1))(Leaf))(2)("bb"))([])

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(v)) + " " + Ashes.Text.fromInt(sumLen(v)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
