// expect: used! 135 1000
// The declining helper is used: called once, its result printed before the rest.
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

// Each closure captures a counted list of trees and escapes as an element of the returned list.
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

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let fs = makeAll(5)

let noise = churn(1000)([])
in
    match fs with
        | f :: _ ->
            Ashes.IO.print(Ashes.Text.fromInt(f(100)) + " " + Ashes.Text.fromInt(sumLen(noise)))
        | [] -> Ashes.IO.print("none")
