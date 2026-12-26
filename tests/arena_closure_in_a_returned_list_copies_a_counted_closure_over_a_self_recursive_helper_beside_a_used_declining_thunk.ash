// expect: used! 3+4|2+3|1+2|! 3+4|2+3|1+2|t3...! 97793 1 1000
// A closure in the arena list a function returns captures a let bound to a counted closure over a
// list of trees and a self-recursive helper (a top-level one, and one local to a function capturing
// a string). The arena closure stores an arena copy of the counted closure, and the copy runs the
// helper's twin, so the owner is released at the end of its scope; each result is read after 1,000
// further allocations, one over a list of 10,000 trees.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Tree =
    | Leaf(Str)
    | Node(Tree, Tree)

let recursive build n =
    match n with
        | 0 -> []
        | _ ->
            Node(n
            |> Ashes.Text.fromInt
            |> Leaf)(n + 1
            |> Ashes.Text.fromInt
            |> Leaf) :: build(n - 1)

let recursive render t =
    match t with
        | Leaf(s) -> s
        | Node(l, r) -> render(l) + "+" + render(r)

let recursive renderAll xs =
    match xs with
        | [] -> ""
        | t :: rest -> render(t) + "|" + renderAll(rest)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let mk n =
    (let trees = build(n)
    in
        given (k) -> renderAll(trees) + k)

let makeAll n =
    (let g = mk(n)
    in
        [given (k) -> g(k)])

let mkLocal n =
    (let trees = build(n)
    in
        let tag = "t" + Ashes.Text.fromInt(n)
        in
            let recursive dots i =
                match i with
                    | 0 -> tag
                    | _ -> dots(i - 1) + "."
            in
                given (k) -> renderAll(trees) + dots(n) + k)

let makeLocal n =
    (let h = mkLocal(n)
    in
        [given (k) -> h(k)])

let callAll n =
    match makeAll(n) with
        | f :: _ -> f("!")
        | [] -> "none"

let callLocal n =
    match makeLocal(n) with
        | f :: _ -> f("!")
        | [] -> "none"

let count n =
    n
    |> makeAll
    |> sumLen

let small = callAll(3)

let local = callLocal(3)

let big = callAll(10000)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + small + " " + local + " " + Ashes.Text.fromInt(Ashes.Text.byteLength(big)) + " " + Ashes.Text.fromInt(count(4)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
