// expect: 6 6040302
// An inlined helper's body reads the top-level function in force where the helper is defined, not a
// caller's local of the same name: the reuse arm's local g must not stand in for the helper's g.
type Tree =
    | Leaf
    | Node(Tree, Int, Tree)

let g x = x + 1

let mk l v r =
    Node(l)(g(v))(r)

let thunk f x =
    given (_u) -> f(x)

let recursive loop n t =
    if n <= 0
    then t
    else
        match t with
            | Leaf ->
                Leaf
                |> mk(Leaf)(n)
                |> loop(n - 1)
            | Node(l, v, r) ->
                let g =
                    given (y) -> y * 100
                in
                    r
                    |> mk(l)(g(v) + n)
                    |> loop(n - 1)

let rootVal t =
    match t with
        | Leaf -> -1
        | Node(l, v, r) -> v

let initial = mk(Leaf)(5)(Leaf)

let shared = loop(3)(initial)
in
    Ashes.IO.print(Ashes.Text.fromInt(rootVal(initial)) + " " + Ashes.Text.fromInt(rootVal(shared)))
