// expect: used! 1a639bc ab4/3 0 | 1000 0,12,24,120000 7000
// Generic functions apply a closure they cannot name and give back a result they made themselves: a
// pair around the closure's answer, a list folded together by a local step. Their callers asked for
// the stages of the closure although none was ever handed over, and took a second reference to the
// result, leaving the first behind, or asked for the pair in the arena, where it was released
// before it was read. The results are read at once in loops of zero,
// one, two and many iterations and kept in a list read after a thousand further allocations.
type Tree =
    | Leaf
    | Node(Tree, Int, List(Str), Tree)

type Ex =
    | Var(Str)
    | Lit(Int)

// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive insert (k: Int) (v: List(Str)) (t: Tree) =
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

let foldTree f start t =
    (let recursive go acc tree =
        match tree with
            | Leaf -> acc
            | Node(l, k, v, r) ->
                go(f(go(acc)(r))(k)(v))(l)
    in go(start)(t))

let entries t =
    (let prepend rest key value = (key, value) :: rest
    in foldTree(prepend)([])(t))

let wrap (o: Maybe(Str)) lower =
    match o with
        | Some(name) -> (lower(Var(name)), Ashes.Text.byteLength(name))
        | None -> (Lit(0), 0)

let recursive render (xs: List((Int, List(Str)))) (acc: Str) =
    match xs with
        | [] -> acc
        | (k, vs) :: rest -> render(rest)(acc + Ashes.Text.fromInt(k) + Ashes.Text.join("")(vs))

let showEx p =
    match p with
        | (Var(s), n) -> s + "/" + Ashes.Text.fromInt(n)
        | (Lit(i), n) -> Ashes.Text.fromInt(i + n)

let tree (n: Int) =
    Leaf
    |> insert(n % 5)(["a" + Ashes.Text.fromInt(n % 7)])
    |> insert(9)(["b", "c"])
    |> insert(3)([])

let helper (n: Int) (t: Tree) =
    n % 3
    |> Ashes.Text.fromInt
    |> render(entries(t))

let recursive loop (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        loop(n - 1)(acc + Ashes.Text.byteLength(n
        |> tree
        |> helper(n)) + Ashes.Text.byteLength((given (e) -> e)
        |> wrap(Some("n" + Ashes.Text.fromInt(n % 9)))
        |> showEx))

let recursive keep (n: Int) acc =
    if n <= 0
    then acc
    else
        keep(n - 1)(entries(tree(n)) :: acc)

let recursive sizes xss (acc: Int) =
    match xss with
        | [] -> acc
        | xs :: rest ->
            sizes(rest)(acc + Ashes.Text.byteLength(render(xs)("")))

let recursive noise (n: Int) acc =
    if n == 0
    then acc
    else noise(n - 1)(Ashes.Text.fromInt(n) :: acc)

let many = keep(1000)([])

let first =
    wrap(Some("ab" + Ashes.Text.fromInt(4)))(given (e) -> e)

let count =
    []
    |> noise(1000)
    |> Ashes.Collection.List.length

let text n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

Ashes.IO.print(usedThunk(0) + " " + render(6
|> tree
|> entries)("") + " " + showEx(first) + " " + showEx(wrap(None)(given (e) -> e)) + " | " + Ashes.Text.fromInt(count) + " " + text(0) + "," + text(1) + "," + text(2) + "," + text(10000) + " " + Ashes.Text.fromInt(sizes(many)(0)))
