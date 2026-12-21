// expect: 6|6|9|12000|1000
// A trait method whose result is a list of a recursive type (or a type holding one) gets no arena
// request, since no arena copy covers it, and its implementation hands the result over owned.
// The call takes it as a dictionary call's result is: at top level, from a method returning a
// part of a fresh argument released after the call, and in a 1,000-iteration loop. The results
// are read after 1,000 further allocations.
import Ashes.Collection.List as List
type Tree =
    | Leaf(Int)
    | Node(List(Tree))

type Box =
    | Box(List(Tree))

trait Seed(a) =
    | first : Unit -> a

trait Part(a) =
    | part : Box -> a

implement Seed(List(Tree)) =
    | first =
        given (_unit) -> [Node([Leaf(1), Leaf(2)]), Node([Leaf(3)])]

implement Seed(Box) =
    | first =
        given (_unit) -> Box([Node([Leaf(1), Leaf(2)]), Node([Leaf(3)])])

implement Part(List(Tree)) =
    | part =
        given (b) ->
            match b with
                | Box(ts) -> ts

let recursive sumTree t =
    match t with
        | Leaf(v) -> v
        | Node(ts) -> sumAll(ts)
and sumAll ts =
    match ts with
        | [] -> 0
        | x :: rest -> sumTree(x) + sumAll(rest)

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let build n = Box([Node([Leaf(n), Leaf(1)]), Leaf(n)])

let kept : List(Tree) = Seed.first(Unit)

let boxed : Box = Seed.first(Unit)

let parted : List(Tree) =
    4
    |> build
    |> Part.part

let recursive loop i acc =
    if i == 0
    then acc
    else
        let xs : List(Tree) = Seed.first(Unit)
        in loop(i - 1)(acc + sumAll(xs) * 2)

let noise =
    []
    |> churn(0)
    |> List.length

match boxed with
    | Box(bs) ->
        Ashes.IO.print(Ashes.Text.fromInt(sumAll(kept)) + "|" + Ashes.Text.fromInt(sumAll(bs)) + "|" + Ashes.Text.fromInt(sumAll(parted)) + "|" + Ashes.Text.fromInt(loop(1000)(0)) + "|" + Ashes.Text.fromInt(noise))
