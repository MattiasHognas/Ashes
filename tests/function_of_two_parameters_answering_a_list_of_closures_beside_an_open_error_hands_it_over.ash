// expect: t2.t102.t202|t3.t103.t203|t6.t106.t206|t11.t111.t211|t2.t102.t202||t4t1.t101.t201|t6.t106.t206#t3.t103.t203|t4.t104.t204|t11.t111.t211|t7.t107.t207|t3.t103.t203||t4t2.t102.t202|t7.t107.t207#2960
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let mks i = [mk(i), mk(i + 100), mk(i + 200)]

let all xs =
    xs
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(".")

let recursive churn i a =
    if i == 0
    then a
    else
        churn(i - 1)(a + Ashes.Text.byteLength(tx(i)))

let runAll t =
    (let _c = churn(40)(0)
    in
        match t with
            | Ok(xs) -> all(xs)
            | Error(_) -> "e")

let last i j =
    (let ys = mks(i + j)
    in Ok(ys))

let chosen i xs =
    (let ys = mks(i + 9)
    in
        Ok(if i % 2 == 0
        then ys
        else xs))

let third i j (k: Int) =
    (let ys = mks(i + j)
    in
        if k == 3
        then Ok([])
        else Ok(ys))

let named i j =
    (let ys = mks(i)
    in Ok((tx(j), ys)))

let runNamed t =
    match t with
        | Ok((s, xs)) -> s + all(xs)
        | Error(_) -> "e"

let code t =
    match t with
        | Ok(xs) -> all(xs)
        | Error(n) -> Ashes.Text.fromInt(n + 1)

let go i =
    (let xs = mks(i + 5)
    in
        Ashes.Text.join("|")([1
        |> last(i)
        |> runAll, 2
        |> last(i)
        |> code, xs
        |> chosen(i)
        |> runAll, xs
        |> chosen(i + 1)
        |> code, 2
        |> third(i)(1)
        |> runAll, 3
        |> third(i)(1)
        |> runAll, 4
        |> named(i)
        |> runNamed, all(xs)]))

let recursive total i acc =
    if i == 0
    then acc
    else
        total(i - 1)(acc + Ashes.Text.byteLength(go(i)))

Ashes.IO.print(go(1) + "#" + go(2) + "#" + Ashes.Text.fromInt(total(30)(0)))
