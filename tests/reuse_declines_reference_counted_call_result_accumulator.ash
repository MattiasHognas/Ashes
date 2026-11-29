// expect: 3 6 6
// A call handing a list over owned on the reference-counted heap (`mk(3)`) is not routed to the
// arena-mode reuse specialization of the function it feeds: that would rewrite the counted cells in
// place and leave the result unowned. The ordinary call releases the argument behind its result.
import Ashes.Collection.List as list
type Pair =
    | Pair(Int, Int)

let recursive bumpAll pairs =
    match pairs with
        | [] -> []
        | Pair(a, b) :: rest -> Pair(b)(a + 1) :: bumpAll(rest)

let recursive mk n =
    if n == 0
    then []
    else Pair(n)(n) :: mk(n - 1)

let pairs =
    3
    |> mk
    |> bumpAll

let recursive firsts pairs =
    match pairs with
        | [] -> []
        | Pair(a, _) :: rest -> a :: firsts(rest)

let recursive sum xs =
    match xs with
        | [] -> 0
        | x :: rest -> x + sum(rest)

let inner (u: Int) =
    3
    |> mk
    |> bumpAll
    |> firsts
    |> sum

Ashes.IO.print(Ashes.Text.fromInt(list.length(pairs)) + " " + Ashes.Text.fromInt(inner(0)) + " " + Ashes.Text.fromInt(3
|> mk
|> firsts
|> sum))
