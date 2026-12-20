// expect: 6|6|seed-7|6|12000|1000
// A constrained body shared by every instance binds a trait method's result at its type variable
// out of a tuple literal it matches on and returns it: the request of the dictionary call taking
// the result over is forwarded through that scratch tuple to the method call, so a List(Tree) or
// Box instance's own counted result is kept by the caller instead of being copied. A string
// instance makes the arena copy the body asks for, which the caller copies as before. The results
// are read after 1,000 allocations, and a 1,000-iteration loop takes the result each time.
import Ashes.Collection.List as List
type Tree =
    | Leaf(Int)
    | Node(List(Tree))

type Box =
    | Box(List(Tree))

trait Seed(a) =
    | first : Unit -> a

implement Seed(Int) =
    | first =
        given (_unit) -> 7

implement Seed(Str) =
    | first =
        given (_unit) -> "seed-" + Ashes.Text.fromInt(7)

implement Seed(List(Tree)) =
    | first =
        given (_unit) -> [Node([Leaf(1), Leaf(2)]), Node([Leaf(3)])]

implement Seed(Box) =
    | first =
        given (_unit) -> Box([Node([Leaf(1), Leaf(2)]), Node([Leaf(3)])])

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

let pick u =
    match (u
    |> Seed.first
    |> Ashes.Text.fromInt, Seed.first(u)) with
        | (_, b) -> b

let kept : List(Tree) = pick(Unit)

let boxed : Box = pick(Unit)

let text : Str = pick(Unit)

let recursive loop i acc =
    if i == 0
    then acc
    else
        let xs : List(Tree) = pick(Unit)
        in loop(i - 1)(acc + sumAll(xs) * 2)

let noise =
    []
    |> churn(0)
    |> List.length

match boxed with
    | Box(bs) ->
        Ashes.IO.print(Ashes.Text.fromInt(sumAll(kept)) + "|" + Ashes.Text.fromInt(sumAll(bs)) + "|" + text + "|" + Ashes.Text.fromInt(Unit
        |> pick
        |> sumAll) + "|" + Ashes.Text.fromInt(loop(1000)(0)) + "|" + Ashes.Text.fromInt(noise))
