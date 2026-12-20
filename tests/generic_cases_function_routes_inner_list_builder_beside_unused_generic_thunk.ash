// expect: 102/text! 102/104/leaf2! 101/text! 101/102/leaf1! 100/text! 100/100/leaf0!
// A function generic in its cases' guard type, whose own result has no type variable, builds its
// expansion with a list builder generic in the same type: the call fixing the guard type routes to
// a copy of the function, inside which the builder's call routes to its copy, so the copied trees
// are released behind the closure result. Every closure runs after 1,000 further allocations. An
// unused generic thunk keeps the closure type out of counted data.
import Ashes.Collection.List.reverse
type Tree =
    | Leaf(Str)
    | Node(Int, Tree)

let thunk f x =
    given (_u) -> f(x)

let recursive render (tree: Tree) =
    match tree with
        | Leaf(name) -> name
        | Node(n, inner) -> Ashes.Text.fromInt(n) + "/" + render(inner)

let recursive shift tree =
    match tree with
        | Node(n, inner) ->
            inner
            |> shift
            |> Node(n + 100)
        | other -> other

let recursive expand cases acc =
    match cases with
        | [] -> reverse(acc)
        | (tree, guard) :: rest -> expand(rest)((shift(tree), guard) :: acc)

let recursive firstGuarded cases =
    match cases with
        | [] -> None
        | (tree, guard) :: rest ->
            match guard with
                | Some(_g) ->
                    Some(given (u: Unit) -> render(tree) + "!")
                | None -> firstGuarded(rest)

let describe cases =
    (let expanded = expand(cases)([])
    in
        match firstGuarded(expanded) with
            | Some(f) -> Some(f)
            | None -> None)

let fresh (n: Int) =
    [(Leaf("skip"), None), (Leaf("leaf" + Ashes.Text.fromInt(n))
    |> Node(n * 2)
    |> Node(n), Some(n))]

let freshText (n: Int) = [(Node(n)(Leaf("text")), Some("t" + Ashes.Text.fromInt(n)))]

let recursive churn (i: Int) acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive collect (i: Int) acc =
    if i >= 3
    then acc
    else
        collect(i + 1)(describe(freshText(i)) :: describe(fresh(i)) :: acc)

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
