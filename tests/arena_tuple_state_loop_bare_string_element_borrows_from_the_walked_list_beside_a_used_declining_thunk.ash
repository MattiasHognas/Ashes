// expect: used! - 2:2:n1 860:4:n1 152601:1092:n1 0::s0 2:s1:n1 1565:n2,n1,s3:n3 0:a0b0 2:b1a1 20959:b41a41 | 1n1 2n2 3n3 4n4 5n5 1000
// A loop over a walked list of strings threads a tuple of a tree, a list and a string, which
// stays in the arena (a recursive type has no inline copy). The string goes on to the successor
// tuple bare: kept as it is, replaced by the walked string, or swapped with another element. The
// arena tuple borrows it, from the walked list or the caller's tuple, which outlive every arena
// tuple the loop builds, and the exit copies the result onto the reference-counted heap with
// references of its own. The results are read after the walked lists are released and 1,000
// further allocations: 0, 1, 2 and 300 strings, and kept across a caller's loop.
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

let recursive keepFirst xs i state =
    match xs with
        | [] -> state
        | x :: rest ->
            match state with
                | (m, acc, first) -> keepFirst(rest)(i + 1)((insert(i * 7919 % 1009)(x)(m), x :: acc, first))

let recursive keepLast xs i state =
    match xs with
        | [] -> state
        | x :: rest ->
            match state with
                | (m, acc, last) -> keepLast(rest)(i + 1)((insert(i * 7919 % 1009)(x)(m), last :: acc, x))

let recursive swapPair xs i state =
    match xs with
        | [] -> state
        | x :: rest ->
            match state with
                | (m, a, b) -> swapPair(rest)(i + 1)((insert(i * 7919 % 1009)(x)(m), b, a))

let showFirst k =
    match names(k)([]) with
        | [] -> "-"
        | w :: _ ->
            match keepFirst(names(k)([]))(0)((Leaf, [], w)) with
                | (m, acc, first) ->
                    Ashes.Text.fromInt(total(m)) + ":" + Ashes.Text.fromInt(lens(acc)(0)) + ":" + first

let showLast k =
    match keepLast(names(k)([]))(0)((Leaf, [], "s" + Ashes.Text.fromInt(k))) with
        | (m, acc, last) ->
            Ashes.Text.fromInt(total(m)) + ":" + Ashes.Text.join(",")(acc) + ":" + last

let showSwap k =
    match swapPair(names(k)([]))(0)((Leaf, "a" + Ashes.Text.fromInt(k), "b" + Ashes.Text.fromInt(k))) with
        | (m, a, b) ->
            Ashes.Text.fromInt(total(m)) + ":" + a + b

let recursive outer k rs =
    if k == 0
    then rs
    else
        outer(k - 1)(keepLast(names(k)([]))(0)((Leaf, [], "o" + Ashes.Text.fromInt(k))) :: rs)

let recursive lastOf rs out =
    match rs with
        | [] -> out
        | r :: more ->
            match r with
                | (_m, acc, last) ->
                    lastOf(more)(out + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(acc)) + last)

let shown = [showFirst(0), showFirst(1), showFirst(2), showFirst(300), showLast(0), showLast(1), showLast(3), showSwap(0), showSwap(1), showSwap(41)]

let kept = outer(5)([])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.join(" ")(shown) + " |" + lastOf(kept)("") + " " + Ashes.Text.fromInt(noise))
