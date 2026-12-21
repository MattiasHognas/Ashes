// expect: used! Full(show(a), show(b), show(c), show(d))|Full(show(a), show(b), show(c), show(d))
// An owned call result built into the loop's growing result moves to a predecessor slot at the next
// call; the successor beside it is a let-bound match arm that walks the parameter's tail.
type E =
    | EVar(Str)
    | ECall(E, E)
    | EAdd(E, E)
    | EStr(Str)
    | ELet(List(Str))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let showCall field = ECall(EVar("show"))(EVar(field))

let recursive appendFields fields fieldNames first result =
    match fields with
        | [] -> EAdd(result)(EStr(")"))
        | field :: tail ->
            let prefix =
                if first
                then ""
                else ", "
            in
                let remainingNames =
                    match fieldNames with
                        | _head :: rest -> rest
                        | [] -> []
                in
                    field
                    |> showCall
                    |> EAdd(EAdd(result)(EStr(prefix)))
                    |> appendFields(tail)(remainingNames)(false)

let recursive render e =
    match e with
        | EVar(name) -> name
        | ECall(f, a) -> render(f) + "(" + render(a) + ")"
        | EAdd(l, r) -> render(l) + render(r)
        | EStr(s) -> s
        | ELet(names) -> Ashes.Text.join(",")(names)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n, n + 1] :: acc)

let built = appendFields(["a", "b", "c", "d"])(["x", "y"])(true)(EStr("Full("))

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let again = appendFields(["a", "b", "c", "d"])([])(true)(EStr("Full("))

Ashes.IO.print(render(built) + "|" + render(again) + (if noise == 1000
then ""
else "!"))
