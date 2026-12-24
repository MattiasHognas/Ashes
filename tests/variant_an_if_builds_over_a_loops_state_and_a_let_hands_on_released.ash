// expect: 77 53 53 93 # q/t8:t5,t6 q/t22:t19,t20 # 1000
// A let names a variant an if builds over a loop's state and the loop hands it on, on every round, on some, through another name, or answers it. A record with a closure takes the same ways.
type Ty =
    | TInt
    | TVar(Int)
    | TFun(List(Ty), Ty)

type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive weigh (ty: Ty) (acc: Int) =
    match ty with
        | TInt -> acc
        | TVar(n) -> acc + n
        | TFun(arguments, result) -> weigh(result)(acc + 3 * Ashes.Collection.List.length(arguments))

let recursive every i n (st: Ty) (last: Ty) (kept: List(Ty)) =
    if i == n
    then
        kept
        |> Ashes.Collection.List.length
        |> weigh(last)
        |> weigh(st)
    else
        let ty =
            if i % 3 != 1
            then TFun([st, last, TVar(i)])(st)
            else TVar(i)
        in every(i + 1)(n)(ty)(st)(ty :: kept)

let recursive some i n (st: Ty) (last: Ty) =
    if i == n
    then
        0
        |> weigh(last)
        |> weigh(st)
    else
        let ty =
            if i % 3 != 1
            then TFun([st, last, TVar(i)])(st)
            else TVar(i)
        in
            if i % 4 == 0
            then some(i + 1)(n)(last)(st)
            else some(i + 1)(n)(ty)(st)

let recursive renamed i n (st: Ty) (last: Ty) =
    if i == n
    then
        0
        |> weigh(last)
        |> weigh(st)
    else
        let ty =
            if i % 3 != 1
            then TFun([st, last, TVar(i)])(st)
            else TVar(i)
        in
            let same = ty
            in renamed(i + 1)(n)(same)(st)

let recursive answered i n (st: Ty) (last: Ty) =
    (let ty =
        if i % 3 != 1
        then TFun([st, last, TVar(i)])(st)
        else TVar(i)
    in
        if i >= n
        then
            0
            |> weigh(last)
            |> weigh(st)
            |> weigh(ty)
        else answered(i + 1)(n)(ty)(st))

let cl s =
    given (u: Unit) -> s

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl, jobs = [tx(i), tx(i + 1)])

let show (v: Run) = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join(",")(v.jobs)

let recursive records i n (st: Run) =
    if i == n
    then st
    else
        let a =
            if i % 2 == 0
            then Run(name = "q", go = st.go, jobs = st.jobs)
            else st
        in
            if i % 5 == 4
            then
                i
                |> mk
                |> records(i + 1)(n)
            else records(i + 1)(n)(a)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let ints = [every(0)(24)(TInt)(TVar(7))([]), some(0)(24)(TInt)(TVar(7)), renamed(0)(24)(TInt)(TVar(7)), answered(0)(24)(TInt)(TVar(7))]

let runs =
    [5
    |> mk
    |> records(0)(3), 5
    |> mk
    |> records(0)(24)]

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let recursive texts f xs =
    match xs with
        | [] -> ""
        | x :: rest -> f(x) + " " + texts(f)(rest)

let number (n: Int) = Ashes.Text.fromInt(n)

Ashes.IO.print(texts(number)(ints) + "# " + texts(show)(runs) + "# " + Ashes.Text.fromInt(noise))
