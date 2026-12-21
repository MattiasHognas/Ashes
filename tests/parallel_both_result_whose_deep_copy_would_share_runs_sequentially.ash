// expect: 21 1000 47
// The right thunk of `both` runs on a worker whose arena the join frees, so its result is deep
// copied back; a named result holding a list of a recursive type, or a closure, is copied only in
// part, so such a `both` runs sequentially and the results are read after 1,000 further
// allocations.
import Ashes.Task.Parallel
import Ashes.Text
import Ashes.IO
type Tree =
    | Leaf(Int)
    | Node(List(Tree))

type Box =
    | Box(List(Tree))

type Action =
    | Action(Int -> Int)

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

let pair =
    Ashes.Task.Parallel.both(given (v) -> 1)(given (v) ->
        5
        |> build
        |> Box)

let actions =
    Ashes.Task.Parallel.both(given (v) -> 2)(given (v) ->
        let names = churn(5)([])
        in
            Action(given (x) -> x + sumLen(names) * 7))

let noise = churn(1000)([])
in
    match (pair, actions) with
        | ((a, Box(ts)), (_, Action(f))) ->
            Ashes.IO.print(Ashes.Text.fromInt(a + sumAll(ts)) + " " + Ashes.Text.fromInt(sumLen(noise)) + " " + Ashes.Text.fromInt(f(12)))
