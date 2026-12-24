// expect: 1 1 | 5 3 | 19 10 | 2095 1048
// A loop hands on a closure over a part of the list it replaces on the same back edge, bound by a let
// or made by a helper, and calls it in the next rounds. The closure captures a function that captures
// functions of its own. 0, 1, 2 and 40 rounds.
let size s =
    ","
    |> Ashes.Text.split(s)
    |> Ashes.Text.join("")
    |> Ashes.Text.byteLength

let tx i = "text" + Ashes.Text.fromInt(i)

let recursive fill n (acc: List(Str)) =
    if n == 0
    then acc
    else fill(n - 1)(tx(n) :: acc)

let churn n =
    Ashes.Collection.List.length(fill(n)([])) - n

let next i = [tx(i), tx(i * i), "x"]

let recursive named i sum (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | f :: _ ->
                let g =
                    given (j: Int) -> j + size(f)
                in
                    named(i - 1)(sum + k(i) + g(i) + churn(50))(next(i))(g)
            | [] -> named(i - 1)(sum)(["b"])(k)

let over f =
    given (j: Int) -> j + size(f)

let recursive helped i sum (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | f :: _ ->
                f
                |> over
                |> helped(i - 1)(sum + k(i) + churn(50))(next(i))
            | [] -> helped(i - 1)(sum)(["b"])(k)

let id (j: Int) = j

let digits (j: Int) = Ashes.Text.fromInt(j)

let line n =
    digits(named(n)(0)(["q"])(id)) + " " + digits(helped(n)(0)(["q"])(id))

Ashes.IO.print(line(0) + " | " + line(1) + " | " + line(2) + " | " + line(40))
