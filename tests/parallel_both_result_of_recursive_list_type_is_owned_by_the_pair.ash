// expect: 21 21 25 18 1000
// A thunk result whose arena copy would be partial (a list of a recursive type) comes back
// reference counted. When `both` runs sequentially it is the tuple literal of the two applications,
// and when only the left thunk returns such a value it is applied between the fork and the join, so
// the pair owns both results as a hand-written pair does, at top level and returned from a function.
// Every result is read after 1,000 further allocations.
// allocations.
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
type Tree =
    | Leaf(Int)
    | Node(List(Tree))

type Box =
    | Box(List(Tree))

let recursive sumTree t =
    match t with
        | Leaf(v) -> v
        | Node(ts) -> sumAll(ts)
and sumAll ts =
    match ts with
        | [] -> 0
        | x :: rest -> sumTree(x) + sumAll(rest)

let recursive build n =
    match n with
        | 0 -> []
        | _ -> Node([Leaf(n), Leaf(1)]) :: build(n - 1)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let make n =
    Ashes.Task.Parallel.both(given (v) -> n)(given (v) ->
        n
        |> build
        |> Box)

let makeLeft n =
    Ashes.Task.Parallel.both(given (v) ->
        n
        |> build
        |> Box)(given (v) -> n)

let right =
    Ashes.Task.Parallel.both(given (v) -> 1)(given (v) ->
        5
        |> build
        |> Box)

let left =
    Ashes.Task.Parallel.both(given (v) ->
        5
        |> build
        |> Box)(given (v) -> 1)

let p1 = make(5)

let p2 = makeLeft(4)

let noise = churn(1000)([])
in
    match ((right, left), (p1, p2)) with
        | (((r, Box(rs)), (Box(ls), l)), ((a, Box(ts)), (Box(us), b))) ->
            Ashes.IO.print(Ashes.Text.fromInt(r + sumAll(rs)) + " " + Ashes.Text.fromInt(l + sumAll(ls)) + " " + Ashes.Text.fromInt(a + sumAll(ts)) + " " + Ashes.Text.fromInt(b + sumAll(us)) + " " + Ashes.Text.fromInt(sumLen(noise)))
