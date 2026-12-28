// expect: 4 4 6 6 6 6 | 4 4 6 6 6 6 | 3
// Three functions whose parameter `x` is handed a new value by their only caller bind `x` again: one in
// both alternatives of an or-pattern, one with `as`, one inside a tuple pattern. Each passes that to a
// loop rebuilding its accumulator. The value is the head of a list and still belongs to it: every
// function gives the same sum twice and the list keeps its values. The `renamed` functions are the same
// with the pattern's name changed.
import Ashes.IO
import Ashes.Text
type T =
    | Leaf(Int)
    | Node(T, Int)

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

let shadowedOr x ts =
    match ts with
        | x :: [] | x :: _ -> bumpShadowed(x)(3) :: []
        | [] -> []

let shadowedAs x ts =
    match ts with
        | (_ as x) :: rest -> bumpShadowed(x)(3) :: rest
        | [] -> []

let shadowedTuple x ts =
    match (ts, 3) with
        | (x :: rest, n) -> bumpShadowed(x)(n) :: rest
        | ([], _) -> []

let renamedOr x ts =
    match ts with
        | y :: [] | y :: _ -> bumpRenamed(y)(3) :: []
        | [] -> []

let renamedAs x ts =
    match ts with
        | (_ as y) :: rest -> bumpRenamed(y)(3) :: rest
        | [] -> []

let renamedTuple x ts =
    match (ts, 3) with
        | (y :: rest, n) -> bumpRenamed(y)(n) :: rest
        | ([], _) -> []

let items = [Leaf(1), Node(Leaf(0))(2)]

let text ts =
    0
    |> totals(ts)
    |> Ashes.Text.fromInt

let shadowed =
    text(shadowedOr(Leaf(7))(items)) + " " + text(shadowedOr(Leaf(7))(items)) + " " + text(shadowedAs(Leaf(7))(items)) + " " + text(shadowedAs(Leaf(7))(items)) + " " + text(shadowedTuple(Leaf(7))(items)) + " " + text(shadowedTuple(Leaf(7))(items))

let renamed =
    text(renamedOr(Leaf(7))(items)) + " " + text(renamedOr(Leaf(7))(items)) + " " + text(renamedAs(Leaf(7))(items)) + " " + text(renamedAs(Leaf(7))(items)) + " " + text(renamedTuple(Leaf(7))(items)) + " " + text(renamedTuple(Leaf(7))(items))

Ashes.IO.print(shadowed + " | " + renamed + " | " + Ashes.Text.fromInt(totals(items)(0)))
