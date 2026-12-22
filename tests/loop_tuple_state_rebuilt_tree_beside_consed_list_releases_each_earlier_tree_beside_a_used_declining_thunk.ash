// expect: used! v699 1000 1000
// The declining helper is used: called once, its result printed before the rest.
// A loop whose state is a tuple of a tree and a list: every iteration matches the tuple, rebuilds
// the tree through a call and conses onto the list. The list cannot hold a part of the tree, so
// the tree an earlier iteration returned is released at the back edge. The result is read after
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

let recursive find k t =
    match t with
        | Leaf -> None
        | Node(l, key, value, r) ->
            if k < key
            then find(k)(l)
            else
                if k > key
                then find(k)(r)
                else Some(value)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive drive i state =
    match state with
        | (m, acc) ->
            if i == 0
            then (m, acc)
            else drive(i - 1)((insert(i * 7919 % 1009)("v" + Ashes.Text.fromInt(i))(m), i :: acc))

match drive(1000)((Leaf, [])) with
    | (m, acc) ->
        let noise = churn(1000)([])
        in
            match find(7)(m) with
                | Some(v) ->
                    Ashes.IO.print(v + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(acc)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
                | None -> Ashes.IO.print("none")
