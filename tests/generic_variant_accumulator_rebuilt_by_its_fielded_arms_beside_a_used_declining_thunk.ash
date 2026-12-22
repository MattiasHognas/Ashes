// expect: f32/s02,s123(g32(x->31(y1)))(s62)(g12(x->11(y1)))10893;f22/s02,s82(g32(x->31(y1)))(s42)(g12(x->11(y1)))10893;f12/s02,s42(g32(x->31(y1)))(s22)(g12(x->11(y1)))10893;
// A loop's three-constructor generic accumulator whose fielded arms rebuild it around their fields
// releases each iteration's scrutinee tree; the result is read after 1,000 further allocations.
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

type Seen(a) =
    | Nothing
    | One(a)
    | Two(a, a)

let recursive unspan (expression: E) =
    match expression with
        | At(_span, inner) -> unspan(inner)
        | Node(_node, inner) -> unspan(inner)
        | other -> other

let recursive rootAndSeen (expression: E) (seen: Seen(E)) =
    match unspan(expression) with
        | Call(function, argument, _isSugar, _layout) ->
            match seen with
                | Nothing -> rootAndSeen(function)(One(argument))
                | One(old) ->
                    old
                    |> Two(argument)
                    |> rootAndSeen(function)
                | Two(newer, older) ->
                    0
                    |> Call(older)(newer)(true)
                    |> Two(argument)
                    |> rootAndSeen(function)
        | root -> (root, seen)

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
        | (root, Nothing) -> render(root) + "/-"
        | (root, One(last)) -> render(root) + "/" + render(last)
        | (root, Two(a, b)) -> render(root) + "/" + render(a) + "," + render(b)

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
    5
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
        rootAndSeen(n
        |> arguments
        |> applyAll(fresh("f" + Ashes.Text.fromInt(n))))(Nothing)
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
