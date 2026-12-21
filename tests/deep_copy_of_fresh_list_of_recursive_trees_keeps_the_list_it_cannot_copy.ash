// expect: 35 1000
import Ashes.Internal
import Ashes.Text
import Ashes.IO
type Tree =
    | Leaf(Int)
    | Node(Tree, Tree)

let recursive build n =
    match n with
        | 0 -> []
        | _ -> Node(Leaf(n))(Leaf(n + 1)) :: build(n - 1)

let recursive sumTree t =
    match t with
        | Leaf(v) -> v
        | Node(l, r) -> sumTree(l) + sumTree(r)

let recursive sumAll xs =
    match xs with
        | [] -> 0
        | t :: rest -> sumTree(t) + sumAll(rest)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let copy =
    5
    |> build
    |> Ashes.Internal.deepCopy

let noise = churn(1000)([])
in
    Ashes.IO.print(Ashes.Text.fromInt(sumAll(copy)) + " " + Ashes.Text.fromInt(sumLen(noise)))
