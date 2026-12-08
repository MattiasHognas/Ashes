// expect: 30 29 l7:7 none 1000 l23:23 l0:0
// A function returning one of its own call results as it is hands that reference over, and the tree it built keeps the parts of released records while an older version reads back unchanged
type Item =
    | key: Int
    | label: Str

type Shape =
    | Leaf
    | Pair(Shape, Int, Str, Shape)

let depth (t: Shape) =
    match t with
        | Leaf -> 0
        | Pair(l, _, _, _) -> 1

let mk (l: Shape) (k: Int) (s: Str) (r: Shape) = Pair(l)(k)(s)(r)

let rotate (t: Shape) =
    match t with
        | Pair(Pair(ll, lk, ls, lr), k, s, r) ->
            r
            |> mk(lr)(k)(s)
            |> mk(ll)(lk)(ls)
        | _ -> t

let rebalance (t: Shape) =
    match t with
        | Leaf -> Leaf
        | Pair(l, k, s, r) ->
            let n = mk(l)(k)(s)(r)
            in
                if depth(l) > depth(r) + 1
                then rotate(n)
                else n

let recursive insert (k: Int) (s: Str) (t: Shape) =
    match t with
        | Leaf -> mk(Leaf)(k)(s)(Leaf)
        | Pair(l, nk, ns, r) ->
            if k < nk
            then
                r
                |> mk(insert(k)(s)(l))(nk)(ns)
                |> rebalance
            else
                r
                |> insert(k)(s)
                |> mk(l)(nk)(ns)
                |> rebalance

let recursive find (k: Int) (t: Shape) =
    match t with
        | Leaf -> "none"
        | Pair(l, nk, ns, r) ->
            if k == nk
            then ns + ":" + Ashes.Text.fromInt(nk)
            else
                if k < nk
                then find(k)(l)
                else find(k)(r)

let recursive count (t: Shape) =
    match t with
        | Leaf -> 0
        | Pair(l, _, _, r) -> count(l) + 1 + count(r)

let insertItem (n: Int) (t: Shape) =
    (let item = Item(key = n * 7 % 30, label = "l" + Ashes.Text.fromInt(n * 7 % 30))
    in insert(item.key)(item.label)(t))

let recursive fill (n: Int) (t: Shape) =
    if n == 29
    then t
    else
        t
        |> insertItem(n)
        |> fill(n + 1)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let older = fill(0)(Leaf)

let newer = insertItem(29)(older)

let spent = noise(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(count(newer)) + " " + Ashes.Text.fromInt(count(older)) + " " + find(7)(older) + " " + find(29 * 7 % 30)(older) + " " + Ashes.Text.fromInt(spent) + " " + find(29 * 7 % 30)(newer) + " " + find(0)(newer))
