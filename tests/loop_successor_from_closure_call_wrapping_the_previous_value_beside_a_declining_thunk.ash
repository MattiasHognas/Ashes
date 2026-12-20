// expect: ((((((.7.)15.)12.)9.)6.)3.) 1000
// A loop parameter kept in the arena takes a closure call's result holding the previous value as; beside an unused declining helper
// its successor: each counted successor is copied into the arena and released, and the result is
// read after further allocations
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

let recursive loop n t f =
    if n <= 0
    then t
    else
        loop(n - 1)(f(t)(n * 3))(f)

let result =
    loop(5)(Node(Leaf)(7)(Leaf))(given (a) ->
        given (b) -> Node(a)(b)(Leaf))

let spent = noise(1000)([])

Ashes.IO.print(render(result) + " " + Ashes.Text.fromInt(spent))
