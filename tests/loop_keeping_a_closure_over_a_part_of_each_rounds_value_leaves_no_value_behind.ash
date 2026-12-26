// expect: t19! t5t19t5 t158t5t5 t104t5t5 7
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    [i
    |> tx
    |> cl, i + 9
    |> tx
    |> cl]

let some i =
    if i % 3 == 0
    then []
    else [mk(i - 1), mk(i + 100)]

let wrap (x: List(Unit -> Str)) =
    match x with
        | f :: _ ->
            given (u: Unit) -> f(Unit) + "!"
        | [] ->
            given (u: Unit) -> "none"

let recursive churn n (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(tx(n) :: acc)

let recursive called (i: Int) (n: Int) k =
    if i == n
    then k(Unit)
    else
        let c = churn(50)([])
        in
            match some(i) with
                | x :: _ ->
                    x
                    |> wrap
                    |> called(i + 1)(n)
                | [] -> called(i + 1)(n)(k)

let recursive written i n (k: Unit -> Str) (g: Unit -> Str) =
    if i == n
    then k(Unit) + g(Unit)
    else
        let c = churn(50)([])
        in
            match mk(i) with
                | f :: _ ->
                    if i % 3 == 0
                    then written(i + 1)(n)(k)(f)
                    else
                        written(i + 1)(n)(k)(given (u: Unit) -> f(Unit) + k(Unit))
                | [] -> written(i + 1)(n)(k)(k)

let recursive beside i n (k: Unit -> Str) (g: Unit -> Str) (st: List(Unit -> Str)) =
    if i == n
    then
        match st with
            | f :: _ -> g(Unit) + f(Unit)
            | [] -> g(Unit)
    else
        let c = churn(50)([])
        in
            match some(i) with
                | _ :: (f :: _) :: _ ->
                    beside(i + 1)(n)(k)(given (u: Unit) -> f(Unit) + k(Unit))([k, f])
                | _ -> beside(i + 1)(n)(k)(k)([g])

let adder (xs: List(Int)) (k: Int) =
    given (x: Int) -> x + k + Ashes.Collection.List.length(xs)

let recursive bound (i: Int) (n: Int) (h: Int -> Int) =
    if i == n
    then h
    else
        let xs = [i, i + 1]
        in
            bound(i + 1)(n)(if i % 4 == 0
            then adder(xs)(i)
            else h)

Ashes.IO.print(called(0)(21)(cl("first")) + " " + written(0)(20)(5
|> tx
|> cl)(6
|> tx
|> cl) + " " + beside(0)(59)(5
|> tx
|> cl)(6
|> tx
|> cl)(mk(9)) + " " + beside(0)(5)(cl("t5"))(cl("t5"))([]) + " " + Ashes.Text.fromInt(bound(0)(7)(adder([])(3))(1)))
