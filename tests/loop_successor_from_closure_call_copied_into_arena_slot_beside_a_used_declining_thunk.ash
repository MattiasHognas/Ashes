// expect: used! ((.1.)25432.) 1000
// The declining helper is used: called once, its result printed before the rest.
// A loop parameter kept in the arena takes a closure call's result, normalized into a counted tree,; beside a used declining helper
// as its successor: the tree is copied into the arena and released, and the result is read after
// further allocations
type Tree =
    | Leaf
    | Node(Tree, Int, Tree)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let recursive render t =
    match t with
        | Leaf -> "."
        | Node(l, s, r) -> "(" + render(l) + Ashes.Text.fromInt(s) + render(r) + ")"

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive loop n t f =
    if n <= 0
    then t
    else
        match t with
            | Leaf -> loop(n - 1)(Leaf)(f)
            | Node(l, s, r) ->
                loop(n - 1)(f(l)(s * 10 + n)(r))(f)

let start =
    Node(Node(Leaf)(1)(Leaf))(2)(Leaf)

let result =
    loop(4)(start)(given (a) ->
        given (b) ->
            given (c) -> Node(c)(b + 1)(a))

let spent = noise(1000)([])

Ashes.IO.print(render(result) + " " + Ashes.Text.fromInt(spent))
