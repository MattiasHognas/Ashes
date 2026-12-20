// expect: 4950 1000
// Parallel.reduce merges in worker arenas the queue frees, so the merge root is deep copied back; a
// root holding a list of a recursive type is copied only in part, so such a reduce runs
// sequentially and its result is read after 1,000 further allocations.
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

let merged =
    100
    |> range(0)
    |> Ashes.Task.Parallel.reduce(merge)(Box([]))(given (x) -> Box([Leaf(x)]))

let noise = churn(1000)([])
in
    match merged with
        | Box(ts) ->
            Ashes.IO.print(Ashes.Text.fromInt(sumAll(ts)) + " " + Ashes.Text.fromInt(sumLen(noise)))
