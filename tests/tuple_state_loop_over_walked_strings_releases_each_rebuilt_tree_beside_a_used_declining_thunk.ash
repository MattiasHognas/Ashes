// expect: used! 152601 300 1000
// The declining helper is used: called once, its result printed before the rest.
// A loop walks a list of strings beside a tuple state holding a tree of strings a callee rebuilds
// and a list: the walked list and its head hold strings, which keep themselves alive, and no part
// of an earlier tree, so each earlier tree is released at the back edge. The tree is read after
// 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Tree =
    | Leaf
    | Node(Tree, Int, Str, Tree)

let recursive insert k v t =
    match t with
        | Leaf -> Node(Leaf)(k)(v)(Leaf)
        | Node(l, key, value, r) ->
            if k < key
            then
                Node(insert(k)(v)(l))(key)(value)(r)
            else
                if k > key
                then
                    r
                    |> insert(k)(v)
                    |> Node(l)(key)(value)
                else Node(l)(k)(v)(r)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive total t =
    match t with
        | Leaf -> 0
        | Node(l, key, value, r) -> total(l) + key + Ashes.Text.byteLength(value) + total(r)

let recursive names n acc =
    if n == 0
    then acc
    else names(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let recursive drive xs i state =
    match xs with
        | [] -> state
        | x :: rest ->
            match state with
                | (m, acc) -> drive(rest)(i + 1)((insert(i * 7919 % 1009)(x)(m), "k" :: acc))

let built =
    match drive(names(300)([]))(0)((Leaf, [])) with
        | (m, acc) -> (m, Ashes.Collection.List.length(acc))

match built with
    | (m, count) ->
        let noise = churn(1000)([])
        in
            Ashes.IO.print(Ashes.Text.fromInt(total(m)) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
