// expect: 6 6 2 0|2|seed-2|0-1-2|1000
// A generic sequential reduce passes `f(h)` and its own recursive result on to `combine` at a type
// variable: the shared body can neither release nor forward those counted results, so the call at a
// concrete instance runs a copy lowered at that type, which releases them as a hand-annotated
// reduce does. Instances: a box of trees merged, a box whose combine keeps only its first argument,
// a list of trees, a string and an integer. Results are read after 1,000 further allocations.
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

let keepFirst a b = a

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + count(r)

let recursive reduce combine identity f xs =
    match xs with
        | [] -> identity
        | h :: [] -> f(h)
        | h :: t ->
            t
            |> reduce(combine)(identity)(f)
            |> combine(f(h))

let boxOf x = Box([Leaf(x), Node([Leaf(x)])])

let merged =
    3
    |> range(0)
    |> reduce(merge)(Box([]))(boxOf)

let first =
    4
    |> range(1)
    |> reduce(keepFirst)(Box([]))(boxOf)

let trees =
    3
    |> range(0)
    |> reduce(given (a) ->
        given (b) -> a)([])(given (x) -> [Leaf(x), Leaf(x)])

let text =
    3
    |> range(0)
    |> reduce(given (a) ->
        given (b) -> a)("")(given (x) -> "seed-" + Ashes.Text.fromInt(x + 2))

let joined =
    3
    |> range(0)
    |> reduce(given (a) ->
        given (b) -> a + "-" + b)("")(given (x) -> Ashes.Text.fromInt(x))

let total =
    3
    |> range(0)
    |> reduce(given (a) ->
        given (b) -> a + b)(0)(given (x) -> x * 2)

let noise = churn(1000)([])

let boxSum b =
    match b with
        | Box(ts) -> sumAll(ts)

Ashes.IO.print(Ashes.Text.fromInt(boxSum(merged)) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(boxSum(first)) + " " + Ashes.Text.fromInt(sumAll(trees)) + "|" + Ashes.Text.fromInt(count(trees)) + "|" + text + "|" + joined + "|" + Ashes.Text.fromInt(count(noise)))
