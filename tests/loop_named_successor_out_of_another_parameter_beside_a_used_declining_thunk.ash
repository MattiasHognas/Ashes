// expect: used! 0=(L>(L>s40/v41)/v40);|0=(L>s41/v42);1=(L>(L>k42/v2)/v1);41=(L>s41/v42);|0=(L>(L>k44/v3)/v2);1=(L>(L>k44/v2)/v1);43=s42;|0=(L>(L>k46/v3)/v2);1=(L>(L>k4/v2)/v1);3=(L>k46/v4);|0=(L>(L>k6/v3)/v2);1=(L>(L>k4/v2)/v1);3=(L>k8/v4);|0=(L>(L>k6/v3)/v2);1=(L>(L>k4/v2)/v1);3=(L>k8/v4);1

// A loop hands its walked parameter a name matched out of another parameter on every iteration, beside a call result whose earlier value is released at each back edge and a used declining helper thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Shape =
    | Leaf
    | Arrow(Shape, Shape, Maybe(Shape))
    | Var(Int)
    | Named(Str)

let fresh formal actual n =
    match formal with
        | Var(id) ->
            Some([(n, Arrow(Leaf)(Arrow(Leaf)(Named("k" + Ashes.Text.fromInt(n + id)))(Some(Var(n + 1))))(Some(Var(n)))), (id, actual)])
        | _ -> None

let recursive show shape =
    match shape with
        | Leaf -> "L"
        | Var(v) -> "v" + Ashes.Text.fromInt(v)
        | Named(name) -> name
        | Arrow(a, b, None) -> "(" + show(a) + ">" + show(b) + ")"
        | Arrow(a, b, Some(r)) -> "(" + show(a) + ">" + show(b) + "/" + show(r) + ")"

let recursive describe pairs =
    match pairs with
        | [] -> ""
        | (id, shape) :: rest -> Ashes.Text.fromInt(id) + "=" + show(shape) + ";" + describe(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) + "x" :: [])

let start i =
    Arrow(Leaf)(Arrow(Leaf)(Named("s" + Ashes.Text.fromInt(i)))(Some(Var(i + 1))))(Some(Var(i)))

let recursive rows arity functionType substitution =
    if arity == 0
    then Some((arity, functionType) :: substitution)
    else
        match functionType with
            | Arrow(_p, inner, row) ->
                let pinned =
                    match row with
                        | None -> Some(substitution)
                        | Some(formalRow) -> fresh(formalRow)(inner)(arity)
                in
                    match pinned with
                        | Some(next) ->
                            match substitution with
                                | (k, taken) :: _ ->
                                    if k == arity + 1
                                    then rows(arity - 1)(taken)(next)
                                    else rows(arity - 1)(inner)(next)
                                | [] -> rows(arity - 1)(inner)(next)
                        | None -> None
            | _ -> Some((-arity, functionType) :: substitution)

let found n i =
    match rows(n)(start(i))([]) with
        | Some(pairs) -> pairs
        | None -> []

let k0 = found(0)(40)

let k1 = found(1)(41)

let k2 = found(2)(42)

let k3 = found(3)(43)

let k5 = found(5)(45)

let big = found(1000)(7)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + describe(k0) + "|" + describe(k1) + "|" + describe(k2) + "|" + describe(k3) + "|" + describe(k5) + "|" + describe(big) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
