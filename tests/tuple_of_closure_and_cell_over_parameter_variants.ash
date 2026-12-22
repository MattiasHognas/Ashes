// expect: a1a1a1 b2,yb2b2 w,c3,zc3,zc3,z d4d4d4ed4 m1m1m1 1000
// A parameter captured by a closure, held by a constructor cell and stored itself, in one tuple, in several orders and types; read after 1,000 further allocations.
type Expr =
    | EVar(Str)
    | EQual(Str, Str)

type Box =
    | Wrap(List(Str))

let mkA name =
    (given (u: Str) -> name, EVar(name), name)

let mkB name =
    (given (u: Str) -> [name, u], EVar(name), name)

let mkC xs =
    (given (u: Str) -> u :: xs, Wrap(xs), xs)

let mkD name =
    (name, EQual(name)(name), given (u: Str) -> u + name)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive many i acc =
    if i == 0
    then acc
    else many(i - 1)(mkA("m" + Ashes.Text.fromInt(i)) :: acc)

let a = mkA("a" + Ashes.Text.fromInt(1))

let b = mkB("b" + Ashes.Text.fromInt(2))

let c = mkC(["c" + Ashes.Text.fromInt(3), "z"])

let d = mkD("d" + Ashes.Text.fromInt(4))

let kept = many(1000)([])

let junk = churn(1000)([])

let sa =
    match a with
        | (f, EVar(n), s) -> f("x") + n + s
        | (_, EQual(x, _), _) -> x

let sb =
    match b with
        | (f, EVar(n), s) ->
            Ashes.Text.join(",")(f("y")) + n + s
        | (_, EQual(x, _), _) -> x

let sc =
    match c with
        | (f, Wrap(ys), zs) ->
            Ashes.Text.join(",")(f("w")) + Ashes.Text.join(",")(ys) + Ashes.Text.join(",")(zs)

let sd =
    match d with
        | (s, EQual(p, q), g) -> s + p + q + g("e")
        | (_, EVar(x), _) -> x

let sk =
    match kept with
        | (f, EVar(n), s) :: _ -> f("k") + n + s
        | _ -> "none"

Ashes.IO.print(sa + " " + sb + " " + sc + " " + sd + " " + sk + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
