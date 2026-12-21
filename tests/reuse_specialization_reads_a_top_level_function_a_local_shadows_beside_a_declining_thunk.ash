// expect: 5 308
// A reuse specialization of upd is lowered at the loop's call, but upd's body reads the top-level
// g in force where upd is defined, not the loop's local g of the same name.
type Tree(A) =
    | Leaf
    | Node(Tree, A, Tree)

let g x = x + 1

let mk l v r = Node(l)(v)(r)

let thunk f x =
    given (_u) -> f(x)

let upd by =
    (let recursive go t =
        match t with
            | Leaf -> Leaf
            | Node(l, v, r) ->
                r
                |> go
                |> mk(go(l))(g(v) + by)
    in go)

let rootVal t =
    match t with
        | Leaf -> -1
        | Node(l, v, r) -> v

let recursive loop n t =
    if n <= 0
    then t
    else
        let g =
            given (y) -> y * 100
        in
            t
            |> upd(g(1))
            |> loop(n - 1)

let initial = Node(Leaf)(5)(Leaf)

let shared = loop(3)(initial)
in
    Ashes.IO.print(Ashes.Text.fromInt(rootVal(initial)) + " " + Ashes.Text.fromInt(rootVal(shared)))
