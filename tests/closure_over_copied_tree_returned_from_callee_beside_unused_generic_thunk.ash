// expect: h3=103/leaf3! h2=102/leaf2! h1=static h0=100/leaf0!
// A callee builds a closure over a part of a recursive tree the caller copied from a fresh counted
// tree, and the caller returns that closure: the copy is released behind a counted copy of the
// closure. A caller joins it with a closure literal and another keeps it in a record, and every
// closure runs after 1,000 further allocations. An unused generic thunk keeps the closure type out of
// counted data.
type Tree =
    | Leaf(Str)
    | Node(Int, Tree)

type Held =
    | label: Str
    | run: Unit -> Str

let thunk f x =
    given (_u) -> f(x)

let recursive render (tree: Tree) =
    match tree with
        | Leaf(name) -> name
        | Node(n, inner) -> Ashes.Text.fromInt(n) + "/" + render(inner)

let shift tree =
    match tree with
        | Node(n, inner) -> Node(n + 100)(inner)
        | other -> other

let pick items =
    match items with
        | [] ->
            given (u: Unit) -> "none"
        | tree :: _rest ->
            given (u: Unit) -> render(tree) + "!"

let wrap (tree: Tree) =
    (let shifted = [shift(tree)]
    in pick(shifted))

let fresh (n: Int) = Node(n)(Leaf("leaf" + Ashes.Text.fromInt(n)))

let choose (n: Int) =
    if n == 1
    then
        given (u: Unit) -> "static"
    else
        n
        |> fresh
        |> wrap

let hold (n: Int) = Held(label = "h" + Ashes.Text.fromInt(n), run = n |> choose)

let recursive churn (i: Int) acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive collect (i: Int) acc =
    if i >= 4
    then acc
    else collect(i + 1)(hold(i) :: acc)

let recursive runAll acc (xs: List(Held)) =
    match xs with
        | [] -> acc
        | x :: rest -> runAll(acc + x.label + "=" + x.run(Unit) + " ")(rest)

let kept = collect(0)([])

let noise = churn(0)([])

match noise with
    | [] ->
        kept
        |> runAll("")
        |> Ashes.IO.print
    | _ ->
        kept
        |> runAll("")
        |> Ashes.IO.print
