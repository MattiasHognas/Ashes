// A string parameter the result reaches only as the head of a cell built for a call stays borrowed:
// the arena cell keeps nothing alive and each result holds strings of its own, read after 1,000
// further allocations while the tuples the arguments came from are gone.
// expect: front1,x2,|y3,|z4,front1,w5,|0
let push (xs: List(Str)) = "front" + Ashes.Text.fromInt(1) :: xs

let keep (xs: List(Str)) = xs

let pair (xs: List(Str)) = (xs, Ashes.Text.fromInt(7))

let recursive joinAll (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | h :: t -> joinAll(t)(acc + h + ",")

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let firstOf (t: (Str, Int)) =
    match t with
        | (s, _) -> s

let viaPush (name: Str) = push(name :: [])

let viaKeep (name: Str) = keep(name :: [])

let viaPair (name: Str) =
    match pair(name :: []) with
        | (xs, _) -> xs

let viaBoth (name: Str) =
    name :: []
    |> push
    |> keep

let a =
    ("x" + Ashes.Text.fromInt(2), 1)
    |> firstOf
    |> viaPush

let b =
    ("y" + Ashes.Text.fromInt(3), 1)
    |> firstOf
    |> viaKeep

let c =
    ("z" + Ashes.Text.fromInt(4), 1)
    |> firstOf
    |> viaPair

let d = viaBoth("w" + Ashes.Text.fromInt(5))

let spent = noise(1000)(0)

Ashes.IO.print(joinAll(a)("") + "|" + joinAll(b)("") + "|" + joinAll(c)("") + joinAll(d)("") + "|" + Ashes.Text.fromInt(spent - spent))
