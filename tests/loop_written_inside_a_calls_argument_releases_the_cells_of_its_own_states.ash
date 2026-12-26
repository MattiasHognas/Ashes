// expect: used!|0:0::s0|3:12:n2,n1,s3:n3|23n2n1f|372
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
                r
                |> insert(k)(v)
                |> Node(l)(key)(value)

let recursive size t =
    match t with
        | Leaf -> 0
        | Node(l, key, value, r) -> size(l) + key + Ashes.Text.byteLength(value) + size(r)

let recursive names n acc =
    if n == 0
    then acc
    else names(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let measured (n: Int) (text: Str) = Ashes.Text.fromInt(n) + text

// The loop is the argument's own: it is lowered while the call around it collects references.
let once k =
    measured(k)(let recursive keepLast xs i state =
        match xs with
            | [] -> state
            | x :: rest ->
                match state with
                    | (m, acc, last) -> keepLast(rest)(i + 1)((insert(i * 7 % 5)(x)(m), last :: acc, x))
    in
        match keepLast(names(k)([]))(0)((Leaf, [], "s" + Ashes.Text.fromInt(k))) with
            | (m, acc, last) ->
                ":" + Ashes.Text.fromInt(size(m)) + ":" + Ashes.Text.join(",")(acc) + ":" + last)

// The same loop, two arguments deep.
let twice k =
    (let recursive keepBoth xs state =
        match xs with
            | [] -> state
            | x :: rest ->
                match state with
                    | (first, acc) -> keepBoth(rest)((x, first :: acc))
    in
        match keepBoth(names(k)([]))(("f", [])) with
            | (first, acc) -> first + Ashes.Text.join("")(acc))
    |> measured(k + 1)
    |> measured(k)

let recursive rounds i acc =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(once(i % 5)) + Ashes.Text.byteLength(twice(i % 4)))

Ashes.IO.print(usedThunk(Unit) + "|" + once(0) + "|" + once(3) + "|" + twice(2) + "|" + Ashes.Text.fromInt(rounds(20)(0)))
