// expect: used!  0:0:0 2:4:2 860:8:4 152601:2184:600 | 25615:282:100 | 2117:16:8 2516:20:10 2762:24:12 2855:28:14 3804:32:16 4600:36:18 1000
// A loop over a walked list of strings threads a tuple of a tree and a list, which stays in the
// arena (a recursive type has no inline copy): each string goes into the tree and is consed onto
// the list twice, as a chain of two cells written in place. Both arena cells borrow the string
// from the walked list, whose cells outlive every arena cell the loop builds, and the exit copies
// the result onto the reference-counted heap with references of its own. The result is read after
// the walked list is released and 1,000 further allocations: 0, 1, 2 and 300 strings, through a
// function, and kept across a caller's loop.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive total t =
    match t with
        | Leaf -> 0
        | Node(l, key, value, r) -> total(l) + key + Ashes.Text.byteLength(value) + total(r)

let recursive names n acc =
    if n == 0
    then acc
    else names(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let recursive lens xs t =
    match xs with
        | [] -> t
        | x :: rest -> lens(rest)(t + Ashes.Text.byteLength(x))

let recursive drive xs i state =
    match xs with
        | [] -> state
        | x :: rest ->
            match state with
                | (m, acc) -> drive(rest)(i + 1)((insert(i * 7919 % 1009)(x)(m), x :: x :: acc))

let build ys =
    match drive(ys)(0)((Leaf, [])) with
        | (m, acc) -> (m, acc)

let recursive outer k rs =
    if k == 0
    then rs
    else
        outer(k - 1)(drive(names(k + 3)([]))(0)((Leaf, [])) :: rs)

let show r =
    match r with
        | (m, acc) ->
            Ashes.Text.fromInt(total(m)) + ":" + Ashes.Text.fromInt(lens(acc)(0)) + ":" + Ashes.Text.fromInt(Ashes.Collection.List.length(acc))

let recursive showAll rs out =
    match rs with
        | [] -> out
        | r :: rest -> showAll(rest)(out + " " + show(r))

let direct =
    [drive(names(0)([]))(0)((Leaf, [])), drive(names(1)([]))(0)((Leaf, [])), drive(names(2)([]))(0)((Leaf, [])), drive(names(300)([]))(0)((Leaf, []))]

let built =
    []
    |> names(50)
    |> build

let kept = outer(6)([])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + showAll(direct)("") + " |" + showAll([built])("") + " |" + showAll(kept)("") + " " + Ashes.Text.fromInt(noise))
