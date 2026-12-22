// expect: used! 6000 a9|a9 b9 c9 d9 e9|x f9
// The declining helper is used: called once, its result printed before the rest.
// As string_parameter_in_cells_of_six_kinds_kept_across_calls, beside a used declining helper.
type Expr =
    | EVar(Str)
    | EPair(Expr, Expr)

type Rec =
    | left: Str
    | right: Str

let fa name = (EVar(name), EVar(name))

let fb name = [name, "b"]

let fc name = Some(name)

let fd name = Rec(left = name, right = "r")

let fe name = EPair(EVar(name))(EVar("x"))

let ff name = name :: ["f"]

let recursive show e =
    match e with
        | EVar(n) -> n
        | EPair(a, b) -> show(a) + "|" + show(b)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let entry i =
    (let s = Ashes.Text.fromInt(i % 10)
    in
        let a =
            match fa("a" + s) with
                | (x, y) -> show(x) + "|" + show(y)
        in
            let b =
                match fb("b" + s) with
                    | h :: _ -> h
                    | [] -> ""
            in
                let c =
                    match fc("c" + s) with
                        | Some(v) -> v
                        | None -> ""
                in
                    let d =
                        match fd("d" + s) with
                            | Rec { left = l } -> l
                    in
                        let e =
                            "e" + s
                            |> fe
                            |> show
                        in
                            let f =
                                match ff("f" + s) with
                                    | h :: _ -> h
                                    | [] -> ""
                            in [a, b, c, d, e, f])

let recursive drive i acc =
    if i == 0
    then acc
    else drive(i - 1)(entry(i + 8) :: acc)

let all = drive(1000)([])

let junk = churn(1000)([])

let total =
    Ashes.Collection.List.foldLeft(given (n) ->
        given (xs) -> n + Ashes.Collection.List.length(xs))(0)(all)

let firstRow =
    match all with
        | row :: _ -> Ashes.Text.join(" ")(row)
        | [] -> ""

Ashes.IO.print(Ashes.Text.fromInt(total + Ashes.Collection.List.length(junk) - 1000) + " " + firstRow)
