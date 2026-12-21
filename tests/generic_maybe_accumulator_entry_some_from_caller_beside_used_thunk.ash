// expect: f32/x->e32(y1)10893;f22/x->e22(y1)10893;f12/x->e12(y1)10893;
// The Maybe accumulator starts as a caller's Some over a part of a fresh tree released after the call. Beside a used generic thunk.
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
        | (root, Some(last)) -> render(root) + "/" + render(last)
        | (root, None) -> render(root) + "/-"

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
        |> applyAll(fresh("f" + Ashes.Text.fromInt(n))))(match nested("e" + Ashes.Text.fromInt(n)) with
            | Call(_, a, _, _) -> Some(a)
            | other -> Some(other))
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
