// expect: yes no
// A loop whose `&&` / `||` right operand calls itself with a grown list beside arms that hand the
// list on unchanged: the grown cells must survive the pass-through arms' back edges.

type Expr =
    | ExprVar(Str)
    | ExprAt(Expr)
    | ExprLet(Str, Expr)

let recursive contains (name: Str) (xs: List(Str)) =
    match xs with
        | [] -> false
        | x :: rest -> x == name || contains(name)(rest)

let recursive forwards (body: Expr) (seen: List(Str)) =
    match body with
        | ExprAt(inner) -> forwards(inner)(seen)
        | ExprVar(candidate) -> contains(candidate)(seen)
        | ExprLet(nested, rest) -> !contains(nested)(seen) && forwards(rest)(nested :: seen)

let recursive shadows (body: Expr) (seen: List(Str)) =
    match body with
        | ExprAt(inner) -> shadows(inner)(seen)
        | ExprVar(candidate) -> !contains(candidate)(seen)
        | ExprLet(nested, rest) -> contains(nested)(seen) || shadows(rest)(nested :: seen)

let suffix =
    Ashes.IO.args
    |> Ashes.Collection.List.length
    |> Ashes.Text.fromInt

let a = "a" + suffix

let b = "b" + suffix

let c = "c" + suffix

let body =
    ExprAt(ExprLet(c)(ExprAt(ExprVar(a))))
    |> ExprLet(b)
    |> ExprAt

let word (flag: Bool) =
    if flag
    then "yes"
    else "no"

Ashes.IO.print(word(forwards(body)([a])) + " " + word(shadows(body)([a])))
