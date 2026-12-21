// expect: 195 1000
// A closure in the list a function returns captures a let bound to a call result,
// a list of trees holding tuples.
// It holds an arena copy sharing nothing with the value, released at the end of its scope;
// the closure runs after 1,000 further allocations.
// Beside an unused generic thunk.
import Ashes.Text
import Ashes.IO
let thunk f x =
    given (_u) -> f(x)

type Tree =
    | Leaf(Int)
    | Node(Tree, (Int, Int), Tree)

let recursive build n =
    match n with
        | 0 -> []
        | _ -> Node(Leaf(n))((n, n * 3))(Leaf(n + 1)) :: build(n - 1)

let recursive sumTree t =
    match t with
        | Leaf(v) -> v
        | Node(l, p, r) ->
            sumTree(l) + (match p with
                | (a, s) -> a + s) + sumTree(r)

let recursive sumAll xs =
    match xs with
        | [] -> 0
        | t :: rest -> sumTree(t) + sumAll(rest)

let makeAll n =
    (let trees = build(n)
    in
        (given (k) -> sumAll(trees) + k) :: (given (k) -> k) :: [])

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let fs = makeAll(5)

let noise = churn(1000)([])
in
    match fs with
        | f :: _ ->
            Ashes.IO.print(Ashes.Text.fromInt(f(100)) + " " + Ashes.Text.fromInt(sumLen(noise)))
        | [] -> Ashes.IO.print("none")
