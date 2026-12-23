// expect: 4 4 | 4 4 | 3
// A function whose parameter `x` is handed a new value by its only caller handles an operation in an arm
// that binds the operation's argument as `x` again, and passes that to a loop rebuilding its accumulator.
// The argument is the head of a list and still belongs to it: both runs give the same value and the list
// keeps its values. `renamed` is the same program with the arm's name changed.
import Ashes.IO
import Ashes.Text
type T =
    | Leaf(Int)
    | Node(T, Int)

capability Pick =
    | pick : T -> T

let recursive bumpShadowed acc n =
    if n <= 0
    then acc
    else
        match acc with
            | Leaf(v) -> bumpShadowed(Leaf(v + 1))(n - 1)
            | Node(l, v) ->
                bumpShadowed(Node(l)(v + 1))(n - 1)

let recursive bumpRenamed acc n =
    if n <= 0
    then acc
    else
        match acc with
            | Leaf(v) -> bumpRenamed(Leaf(v + 1))(n - 1)
            | Node(l, v) ->
                bumpRenamed(Node(l)(v + 1))(n - 1)

let value t =
    match t with
        | Leaf(v) -> v
        | Node(_l, v) -> v

let recursive totals ts sum =
    match ts with
        | [] -> sum
        | h :: t -> totals(t)(sum + value(h))

let none = Leaf(0)

let first ts =
    match ts with
        | h :: _ -> h
        | [] -> none

let shadowed x ts =
    handle ts
    |> first
    |> Pick.pick with
        | Pick.pick(x) ->
            3
            |> bumpShadowed(x)
            |> resume
        | return(r) -> r

let renamed x ts =
    handle ts
    |> first
    |> Pick.pick with
        | Pick.pick(y) ->
            3
            |> bumpRenamed(y)
            |> resume
        | return(r) -> r

let items = [Leaf(1), Node(Leaf(0))(2)]

let s1 =
    items
    |> shadowed(Leaf(7))
    |> value

let s2 =
    items
    |> shadowed(Leaf(7))
    |> value

let r1 =
    items
    |> renamed(Leaf(7))
    |> value

let r2 =
    items
    |> renamed(Leaf(7))
    |> value

Ashes.IO.print(Ashes.Text.fromInt(s1) + " " + Ashes.Text.fromInt(s2) + " | " + Ashes.Text.fromInt(r1) + " " + Ashes.Text.fromInt(r2) + " | " + Ashes.Text.fromInt(totals(items)(0)))
