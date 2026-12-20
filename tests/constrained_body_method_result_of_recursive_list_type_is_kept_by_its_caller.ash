// expect: 6|6|6|9|6|12000|12000|1000
// A constrained body shared by every instance returns a trait method's result at its type
// variable as it is. It asks the method for an arena copy, which a list of a recursive type (or a
// type holding one) has none of, so the instance returns its own counted result and says so to
// the dictionary call that asked, through the body: the call keeps the value instead of copying
// it. Covered: a List(Tree) and a Box instance at top level, a body binding the result before
// returning it, a result passed straight to a function, an instance returning a part of a fresh
// argument released after the call, and 1,000-iteration loops. The results are read after 1,000
// further allocations.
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

implement Seed(Int) =
    | first =
        given (_unit) -> 7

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

let pick u = Seed.first(u)

let pickBound u =
    (let r = Seed.first(u)
    in r)

let takePart b = Part.part(b)

let build n = Box([Node([Leaf(n), Leaf(1)]), Leaf(n)])

let kept : List(Tree) = pick(Unit)

let boxed : Box = pick(Unit)

let bound : List(Tree) = pickBound(Unit)

let parted : List(Tree) =
    4
    |> build
    |> takePart

let direct =
    Unit
    |> pick
    |> sumAll

let recursive loop i acc =
    if i == 0
    then acc
    else
        let xs : List(Tree) = pick(Unit)
        in loop(i - 1)(acc + sumAll(xs) * 2)

let recursive loopBox i acc =
    if i == 0
    then acc
    else
        let b : Box = pick(Unit)
        in
            match b with
                | Box(ts) -> loopBox(i - 1)(acc + sumAll(ts) * 2)

let noise =
    []
    |> churn(0)
    |> List.length

match boxed with
    | Box(bs) ->
        Ashes.IO.print(Ashes.Text.fromInt(sumAll(kept)) + "|" + Ashes.Text.fromInt(sumAll(bs)) + "|" + Ashes.Text.fromInt(sumAll(bound)) + "|" + Ashes.Text.fromInt(sumAll(parted)) + "|" + Ashes.Text.fromInt(direct) + "|" + Ashes.Text.fromInt(loop(1000)(0)) + "|" + Ashes.Text.fromInt(loopBox(1000)(0)) + "|" + Ashes.Text.fromInt(noise))
