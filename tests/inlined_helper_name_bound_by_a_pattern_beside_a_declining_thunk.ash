// expect: 5 2849 7
// A pattern binder named like a top-level inlinable helper is another function: a call to it inside
// a reuse arm is not the helper's inlined body (the helper's body was spliced in before).
type Tree =
    | Leaf
    | Node(Tree, Int, Tree)

let mk l v r = Node(l)(v)(r)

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
                match (n, given (a) ->
                    given (b) ->
                        given (c) -> Node(c)(b * 7)(a)) with
                    | (_, mk) ->
                        r
                        |> mk(l)(v + n)
                        |> loop(n - 1)

let rootVal t =
    match t with
        | Leaf -> -1
        | Node(l, v, r) -> v

let initial = mk(Leaf)(5)(Leaf)

let shared = loop(3)(initial)

let viaLocal n =
    let mk =
        given (a) ->
            given (b) ->
                given (c) -> b + n
    in mk(Leaf)(n)(Leaf)
in
    Ashes.IO.print(Ashes.Text.fromInt(rootVal(initial)) + " " + Ashes.Text.fromInt(rootVal(shared)) + " " + Ashes.Text.fromInt(viaLocal(3) + 1))
