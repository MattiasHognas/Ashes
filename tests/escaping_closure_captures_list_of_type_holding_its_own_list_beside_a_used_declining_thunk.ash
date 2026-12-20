// expect: used! 135|8|24|508500|1000
// The declining helper is used: called once, its result printed before the rest.
// An escaping closure captures a counted list of a type whose constructor holds a list of its own
// type (`Node(List(Tree))`). The arena copy of the capture shares nothing with it: the list copier
// copies each head through the type's copier, which copies the inner list the same way, so the
// counted list is released behind the copy instead of being kept alive by the closure. Closures
// are read after 1,000 allocations (one captures a part of a fresh value released after the call),
// and a loop makes and calls one per iteration. A used helper declines its closure type to
// reference-counted data.
import Ashes.Text
import Ashes.IO
type Tree =
    | Leaf(Int)
    | Node(List(Tree))

type Box =
    | Box(List(Tree))

let recursive build n =
    match n with
        | 0 -> []
        | _ -> Node([Leaf(n), Node([Leaf(n + 1), Node([])])]) :: build(n - 1)

let recursive sumTree t =
    match t with
        | Leaf(v) -> v
        | Node(ts) ->
            sumTree(match ts with
                | [] -> Leaf(0)
                | a :: _ -> a) + (match ts with
                | _ :: b :: _ -> sumTree(b)
                | _ -> 0)

let recursive sumAll xs =
    match xs with
        | [] -> 0
        | t :: rest -> sumTree(t) + sumAll(rest)

let makeSum n =
    (let trees = build(n)
    in
        given (k) -> sumAll(trees) + k)

let makeFrom box =
    match box with
        | Box(ts) ->
            given (k) -> sumAll(ts) + k

let makeFirst n =
    (let trees = build(n)
    in
        given (k) ->
            match trees with
                | t :: _ -> sumTree(t) + k
                | [] -> k)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let recursive loop i acc =
    if i == 0
    then acc
    else loop(i - 1)(acc + makeSum(2)(i))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let f = makeSum(5)

let g = makeFirst(3)

let h =
    4
    |> build
    |> Box
    |> makeFrom

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(f(100)) + "|" + Ashes.Text.fromInt(g(1)) + "|" + Ashes.Text.fromInt(h(0)) + "|" + Ashes.Text.fromInt(loop(1000)(0)) + "|" + Ashes.Text.fromInt(sumLen(noise)))
