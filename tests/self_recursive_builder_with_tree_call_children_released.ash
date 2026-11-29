// expect: 16 8000 18
// A recursive builder whose node holds its own recursive result beside a fresh tree another call
// returns builds every node on the reference-counted heap, so the whole tree is released.
type Tree =
    | Leaf
    | Node(Tree, Int, Tree)

let recursive size t =
    match t with
        | Leaf -> 0
        | Node(l, v, r) -> 1 + size(l) + size(r)

let mk n =
    Leaf
    |> Node(Leaf)(2)
    |> Node(Node(Leaf)(1)(Leaf))(n)

let recursive grow n =
    if n <= 0
    then Leaf
    else
        n
        |> mk
        |> Node(grow(n - 1))(n)

let recursive both n =
    match n with
        | 0 ->
            0
            |> mk
            |> Node(Leaf)(0)
        | _ ->
            n - 1
            |> both
            |> Node(both(n - 1))(n)

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(4
|> grow
|> size) + " " + show(2000
|> grow
|> size) + " " + show(size(both(2)) - 1))
