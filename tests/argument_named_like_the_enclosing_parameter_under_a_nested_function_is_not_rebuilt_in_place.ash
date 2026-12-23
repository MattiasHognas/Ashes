// expect: 7 7 | 7 7 | 3
// A function whose parameter `x` is handed a new value by its only caller declares a function inside it
// whose parameter is also called `x`, calls that with the head of a list, and the inner function passes
// its `x` to a loop rebuilding its accumulator. The head still belongs to the list: both runs over it give
// the same sum and the list keeps its values. `renamed` is the same program with the inner parameter
// under another name.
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

let first ts d =
    match ts with
        | h :: _ -> h
        | [] -> d

let shadowed x ts =
    (let inner x = bumpShadowed(x)(3)
    in
        inner(first(ts)(Leaf(0))) :: ts)

let renamed x ts =
    (let inner y = bumpRenamed(y)(3)
    in
        inner(first(ts)(Leaf(0))) :: ts)

let items = [Leaf(1), Node(Leaf(0))(2)]

let s1 =
    totals(shadowed(Leaf(7))(items))(0)

let s2 =
    totals(shadowed(Leaf(7))(items))(0)

let r1 =
    totals(renamed(Leaf(7))(items))(0)

let r2 =
    totals(renamed(Leaf(7))(items))(0)

Ashes.IO.print(Ashes.Text.fromInt(s1) + " " + Ashes.Text.fromInt(s2) + " | " + Ashes.Text.fromInt(r1) + " " + Ashes.Text.fromInt(r2) + " | " + Ashes.Text.fromInt(totals(items)(0)))
