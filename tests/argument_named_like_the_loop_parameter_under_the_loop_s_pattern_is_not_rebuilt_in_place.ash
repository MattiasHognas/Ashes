// expect: 9 9 | 9 9 | 3
// A loop whose parameter `x` is handed a new value by its only outside caller walks a list with a pattern
// that binds each element as `x` again, hands that on as its next `x` and passes it to a second loop
// rebuilding its accumulator. The elements still belong to the list: both runs over it give the same sum
// and the list keeps its values. `renamed` is the same program with the pattern's name changed.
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

let recursive shadowed x ts acc =
    match ts with
        | [] -> acc
        | x :: rest -> shadowed(x)(rest)(bumpShadowed(x)(3) :: acc)

let recursive renamed x ts acc =
    match ts with
        | [] -> acc
        | y :: rest -> renamed(y)(rest)(bumpRenamed(y)(3) :: acc)

let items = [Leaf(1), Node(Leaf(0))(2)]

let s1 =
    totals(shadowed(Leaf(7))(items)([]))(0)

let s2 =
    totals(shadowed(Leaf(7))(items)([]))(0)

let r1 =
    totals(renamed(Leaf(7))(items)([]))(0)

let r2 =
    totals(renamed(Leaf(7))(items)([]))(0)

Ashes.IO.print(Ashes.Text.fromInt(s1) + " " + Ashes.Text.fromInt(s2) + " | " + Ashes.Text.fromInt(r1) + " " + Ashes.Text.fromInt(r2) + " | " + Ashes.Text.fromInt(totals(items)(0)))
