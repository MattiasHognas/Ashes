// expect: f32/s6210893;f22/s4210893;f12/s2210893;
// A generic three-constructor accumulator matched on its nullary constructor and rebuilt with a field in a loop. Beside a used generic thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Opt(a) =
    | Nada
    | Uno(a)
    | Duo(a, a)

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

let recursive rootAndLast (expression: E) (lastArgument: Opt(E)) =
    match unspan(expression) with
        | Call(function, argument, _isSugar, _layout) ->
            match lastArgument with
                | Nada -> rootAndLast(function)(Uno(argument))
                | Uno(_alreadyLast) -> rootAndLast(function)(lastArgument)
                | Duo(_x, _y) -> rootAndLast(function)(lastArgument)
        | root -> (root, lastArgument)

let recursive render e =
    match e with
        | At(_, i) -> render(i)
        | Node(n, i) -> "#" + Ashes.Text.fromInt(n) + render(i)
        | Call(f, a, _, _) -> render(f) + "(" + render(a) + ")"
        | Var(name) -> name
        | Lam(name, body, _) -> name + "->" + render(body)

let recursive applyAll (callee: E) (arguments: List(E)) =
    match arguments with
        | [] -> callee
        | argument :: rest ->
            applyAll(0
            |> Call(callee)(At(0)(argument))(false)
            |> Node(7))(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(Ashes.Text.byteLength(n
        |> Call(Var("junk" + Ashes.Text.fromInt(n)))(Var("zz"))(false)
        |> render) + acc)

let show result =
    match result with
        | (root, Uno(last)) -> render(root) + "/" + render(last)
        | (root, Nada) -> render(root) + "/-"
        | (root, Duo(x, _)) -> render(x)

let fresh tag =
    Var(tag + Ashes.Text.fromInt(Ashes.Text.byteLength(tag)))

let nested tag =
    Call(fresh("g" + tag))(Lam("x")(Call(fresh(tag))(fresh("y"))(false)(1))(Some("t")))(true)(2)

let recursive upTo k =
    if k == 0
    then []
    else
        Ashes.Collection.List.append(upTo(k - 1))([k - 1])

let arguments n =
    3
    |> upTo
    |> Ashes.Collection.List.map(given (i: Int) ->
        if i % 2 == 0
        then fresh("s" + Ashes.Text.fromInt(i * n))
        else
            i
            |> Ashes.Text.fromInt
            |> nested)

let once n =
    (let result =
        rootAndLast(n
        |> arguments
        |> applyAll(fresh("f" + Ashes.Text.fromInt(n))))(Nada)
    in
        let junk = churn(1000)(0)
        in show(result) + Ashes.Text.fromInt(junk))

let recursive loop i acc =
    if i == 0
    then acc
    else loop(i - 1)(acc + once(i) + ";")

""
|> loop(Ashes.Text.byteLength(usedThunk(0)) - 2)
|> Ashes.IO.print
