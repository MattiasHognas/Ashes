// expect: f3/#5yf2/#5yf1/#5y
// A generic Maybe accumulator matched on None and rebuilt as Some in a loop releases each Some cell. Beside a used generic thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type E =
    | At(Int, E)
    | Node(Int, E)
    | Call(E, E, Bool, Int)
    | Var(Str)
    | Lam(Str, E, Maybe(Str))

let recursive unspan (expression: E) =
    match expression with
        | At(_span, inner) -> unspan(inner)
        | Node(_node, inner) -> unspan(inner)
        | other -> other

let recursive rootAndLast (expression: E) (lastArgument: Maybe(E)) =
    match unspan(expression) with
        | Call(function, argument, _isSugar, _layout) ->
            match lastArgument with
                | None -> rootAndLast(function)(Some(argument))
                | Some(_alreadyLast) -> rootAndLast(function)(lastArgument)
        | root -> (root, lastArgument)

let recursive render e =
    match e with
        | At(_, i) -> render(i)
        | Node(n, i) -> "#" + Ashes.Text.fromInt(n) + render(i)
        | Call(f, a, _, _) -> render(f) + "(" + render(a) + ")"
        | Var(name) -> name
        | Lam(name, body, _) -> name + "->" + render(body)

let tree n =
    0
    |> Call(0
    |> Call(Node(3)(Var("f" + Ashes.Text.fromInt(n))))(Node(4)(Var("x")))(false)
    |> Node(2))(Node(5)(Var("y")))(false)
    |> Node(1)

let once n =
    match rootAndLast(tree(n))(None) with
        | (root, Some(last)) -> render(root) + "/" + render(last)
        | (root, None) -> render(root)

let recursive loop i acc =
    if i == 0
    then acc
    else loop(i - 1)(acc + once(i))

""
|> loop(Ashes.Text.byteLength(usedThunk(0)) - 2)
|> Ashes.IO.print
