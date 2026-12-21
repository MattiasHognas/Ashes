// expect: f32/e32(k1)(s62)(g12(x->11(y1)))(s02)|#7#7#7f32(s02)(g12(x->11(y1)))(s62)|s/e32(k1)10893;f22/e22(k1)(s42)(g12(x->11(y1)))(s02)|#7#7#7f22(s02)(g12(x->11(y1)))(s42)|s/e22(k1)10893;f12/e12(k1)(s22)(g12(x->11(y1)))(s02)|#7#7#7f12(s02)(g12(x->11(y1)))(s22)|s/e12(k1)10893;
// A loop's generic Maybe accumulator rebuilt by its Some arm starts from a value the caller keeps and
// reads again after the loop and after 1,000 further allocations.
// Beside a used declining thunk.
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
                | Some(old) ->
                    0
                    |> Call(old)(argument)(false)
                    |> Some
                    |> rootAndLast(function)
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
    (let start =
        3
        |> Call(fresh("e" + Ashes.Text.fromInt(n)))(fresh("k"))(false)
        |> Some
    in
        let tree =
            n
            |> arguments
            |> applyAll(fresh("f" + Ashes.Text.fromInt(n)))
        in
            let result = rootAndLast(tree)(start)
            in
                let junk = churn(1000)(0)
                in show(result) + "|" + render(tree) + "|" + show((Var("s"), start)) + Ashes.Text.fromInt(junk))

let recursive loop i acc =
    if i == 0
    then acc
    else loop(i - 1)(acc + once(i) + ";")

""
|> loop(Ashes.Text.byteLength(usedThunk(0)) - 2)
|> Ashes.IO.print
