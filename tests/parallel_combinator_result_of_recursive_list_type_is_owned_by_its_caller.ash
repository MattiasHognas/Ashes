// expect: 210 4950 110 1000
// A data-parallel combinator whose result's arena copy would be partial (a list of a recursive
// type) cannot run on workers. Its sequential fallback runs the combinator's specialization at the
// concrete result type, whose `both` is then a tuple literal, and applies it as a source call, so
// the caller owns the result; a fresh list of scalars it reduces is released after the call. The
// results are read after 1,000 further allocations.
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

let recursive range lo hi =
    if lo >= hi
    then []
    else lo :: range(lo + 1)(hi)

let merge a b =
    match (a, b) with
        | (Box(xs), Box(ys)) -> Box([Node(xs), Node(ys)])

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let recursive trees lo hi =
    if lo >= hi
    then []
    else Node([Leaf(lo), Leaf(1)]) :: trees(lo + 1)(hi)

let reduceTrees n =
    n
    |> trees(0)
    |> Ashes.Task.Parallel.reduce(merge)(Box([]))(given (t) -> Box([t]))

let a = reduceTrees(20)

let b =
    100
    |> range(0)
    |> Ashes.Task.Parallel.reduce(merge)(Box([]))(given (x) -> Box([Leaf(x)]))

let c =
    10
    |> trees(0)
    |> Ashes.Task.Parallel.map(given (t) -> Node([t, t]))

let noise = churn(1000)([])
in
    match (a, b) with
        | (Box(ts), Box(us)) ->
            Ashes.IO.print(Ashes.Text.fromInt(sumAll(ts)) + " " + Ashes.Text.fromInt(sumAll(us)) + " " + Ashes.Text.fromInt(sumAll(c)) + " " + Ashes.Text.fromInt(sumLen(noise)))
