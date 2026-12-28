// expect: used! 0:0 2:1 4:2 1092:300 0 0 20332 0:0 2:2 30042:171 | n1 n2,n1 n3,n2,n1 n4,n3,n2,n1 1000
// A loop threads a tuple of a tree and a list of strings, inserting each walked string into the
// tree and consing it onto the list. Its exit arm binds the state's parts under the same names as
// the arm that loops (`(_m, acc) -> acc`), returning one part alone. The successor names `acc`
// bare, but the name it reads is the binding in the back edge's scope, a list of strings that
// cannot hold the tree, so the earlier iteration's tree is released at the back edge. Also with
// the tree returned alone, and with the exit arm binding `acc` to the tree. The results are read
// after 1,000 further allocations: 0, 1, 2 and 300 strings, and kept across a caller's loop.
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

let recursive listOnly xs i state =
    match xs with
        | [] ->
            match state with
                | (_m, acc) -> acc
        | x :: rest ->
            match state with
                | (m, acc) -> listOnly(rest)(i + 1)((insert(i * 7919 % 1009)(x)(m), x :: acc))

let recursive treeOnly xs i state =
    match xs with
        | [] ->
            match state with
                | (m, _acc) -> m
        | x :: rest ->
            match state with
                | (m, acc) ->
                    if i % 3 == 0
                    then treeOnly(rest)(i + 1)((m, x :: acc))
                    else treeOnly(rest)(i + 1)((insert(i * 7919 % 1009)(x)(m), x :: acc))

let recursive renamed xs i state =
    match xs with
        | [] ->
            match state with
                | (acc, ys) -> (total(acc), ys)
        | x :: rest ->
            match state with
                | (m, acc) ->
                    match acc with
                        | [] -> renamed(rest)(i + 1)((insert(i * 7919 % 1009)(x)(m), [x]))
                        | h :: more -> renamed(rest)(i + 1)((insert(i * 7919 % 1009)(h)(m), x :: h :: more))

let showList k =
    (let acc =
        listOnly(names(k)([]))(0)((Leaf, []))
    in
        Ashes.Text.fromInt(lens(acc)(0)) + ":" + Ashes.Text.fromInt(Ashes.Collection.List.length(acc)))

let showTree k =
    (Leaf, [])
    |> treeOnly(names(k)([]))(0)
    |> total
    |> Ashes.Text.fromInt

let showRenamed k =
    match renamed(names(k)([]))(0)((Leaf, [])) with
        | (t, ys) ->
            Ashes.Text.fromInt(t) + ":" + Ashes.Text.fromInt(lens(ys)(0))

let recursive outer k kept =
    if k == 0
    then kept
    else
        outer(k - 1)(listOnly(names(k)([]))(0)((Leaf, [])) :: kept)

let recursive lengths ls out =
    match ls with
        | [] -> out
        | l :: more -> lengths(more)(out + " " + Ashes.Text.join(",")(l))

let shown = [showList(0), showList(1), showList(2), showList(300), showTree(0), showTree(1), showTree(60), showRenamed(0), showRenamed(1), showRenamed(60)]

let kept = outer(4)([])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.join(" ")(shown) + " |" + lengths(kept)("") + " " + Ashes.Text.fromInt(noise))
