// expect: used!k5+u|k5 k50
// The string parameter captured by a returned closure beside an arena cell naming it; both used after 1,000 further allocations. Beside a used declining helper.
type Expr =
    | EVar(Str)
    | EQual(Str, Str)

let mk name =
    (given (u: Str) -> name + u, EVar(name), name)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let t = mk("k" + Ashes.Text.fromInt(5))

let junk = churn(1000)([])

let shown =
    match t with
        | (f, EVar(n), s) -> f("+u") + "|" + n + " " + s
        | (_, EQual(a, _), _) -> a

Ashes.IO.print(usedThunk(0) + shown + Ashes.Text.fromInt(Ashes.Collection.List.length(junk) - 1000))
