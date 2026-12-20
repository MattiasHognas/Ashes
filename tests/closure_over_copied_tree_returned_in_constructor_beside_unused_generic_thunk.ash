// expect: 102/leaf2! 101/leaf1! 100/leaf0!
// A callee builds a closure over a part of a recursive tree the caller copied from a fresh counted
// tree, and the caller returns it inside a constructor: the copy is released behind a counted copy
// of the result, which is kept in a list and run after 1,000 further allocations.
type Tree =
    | Leaf(Str)
    | Node(Int, Tree)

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
        | [] -> None
        | tree :: _rest ->
            Some(given (u: Unit) -> render(tree) + "!")

let wrap (tree: Tree) =
    (let shifted = [shift(tree)]
    in
        match pick(shifted) with
            | Some(f) -> Some(f)
            | None -> None)

let fresh (n: Int) = Node(n)(Leaf("leaf" + Ashes.Text.fromInt(n)))

let recursive churn (i: Int) acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive collect (i: Int) acc =
    if i >= 3
    then acc
    else
        collect(i + 1)(wrap(fresh(i)) :: acc)

let recursive runAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest ->
            match x with
                | Some(f) -> runAll(acc + f(Unit) + " ")(rest)
                | None -> runAll(acc + "none ")(rest)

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
