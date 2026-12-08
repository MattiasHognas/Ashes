// expect: 64|2080|64|1
// A queued reduce whose combine builds a node over both operands unchanged, so a merge result
// shares the whole of two other items, often built by two other workers. Every worker releases the
// items it holds once the root is copied out; the copy is read after the queue is gone.
import Ashes.IO
import Ashes.Text
import Ashes.Task.Parallel
type Tree =
    | Leaf(Int, Str)
    | Node(Tree, Tree)

let recursive range lo hi =
    if lo >= hi
    then []
    else lo :: range(lo + 1)(hi)

let leaf n =
    n
    |> Ashes.Text.fromInt
    |> Leaf(n)

let join a b = Node(a)(b)

let recursive count t =
    match t with
        | Leaf(_n, _s) -> 1
        | Node(a, b) -> count(a) + count(b)

let recursive total t =
    match t with
        | Leaf(n, _s) -> n
        | Node(a, b) -> total(a) + total(b)

let recursive lengths t =
    match t with
        | Leaf(_n, s) -> Ashes.Text.length(s) - Ashes.Text.length(s) + 1
        | Node(a, b) -> lengths(a) + lengths(b)

let recursive leftmost t =
    match t with
        | Leaf(n, _s) -> n
        | Node(a, _b) -> leftmost(a)

let tree =
    65
    |> range(1)
    |> Ashes.Task.Parallel.reduce(join)(Leaf(0)("0"))(leaf)
in
    Ashes.IO.print(Ashes.Text.fromInt(count(tree)) + "|" + Ashes.Text.fromInt(total(tree)) + "|" + Ashes.Text.fromInt(lengths(tree)) + "|" + Ashes.Text.fromInt(leftmost(tree)))
