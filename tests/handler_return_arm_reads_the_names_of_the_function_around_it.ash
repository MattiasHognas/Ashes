// expect: 13 t4t5t3t4t2t3t1t2 t4t5t4t3t4t3t2t3t2t1t2t1 t4t6t5t3t5t4t2t4t3t1t3t2 t16t4t14t3t12t2t10t1 a!;a!;;
capability Num =
    | next : Int -> Int

capability Say =
    | word : Str -> Str

let tx i = "t" + Ashes.Text.fromInt(i)

let seven = 7

let recursive times f i acc =
    if i == 0
    then acc
    else times(f)(i - 1)(acc + f(i))

let added k n =
    handle perform Num.next(n) + 1 with
        | Num.next(s) -> resume(s + 1)
        | return(v) -> v + k

let prefixed (k: Str) n =
    handle perform Num.next(n) with
        | Num.next(s) -> resume(s + 1)
        | return(v) -> k + tx(v)

let captured n =
    (let k = tx(n)
    in
        let g =
            given (x: Int) -> k + tx(x)
        in
            handle perform Num.next(n) with
                | Num.next(s) -> resume(s + 1)
                | return(v) -> g(v) + k)

let matched (xs: List(Str)) n =
    match xs with
        | [] -> "none"
        | x :: rest ->
            handle Ashes.Collection.List.length(rest) + perform Num.next(n) with
                | Num.next(s) -> resume(s + 1)
                | return(v) -> x + tx(v) + Ashes.Text.join(".")(rest)

let folded v n =
    handle perform Num.next(n) with
        | Num.next(s) ->
            let r = resume(s + 1)
            in r + tx(s)
        | return(w) -> tx(w + v + seven)

let ofList found =
    match found with
        | Some(xs) -> Ashes.Text.join(",")(xs) + ";"
        | None -> "-"

let recursive said show xs acc =
    match xs with
        | [] -> acc
        | v :: rest -> said(show)(rest)(acc + show(Some(v)))

let line n =
    handle said(ofList)([[perform Say.word(n)]])("") with
        | Say.word(s) -> resume(s + "!")
        | return(v) -> v + ofList(Some([v]))

[1
|> added(10)
|> Ashes.Text.fromInt, times(given (i) ->
    prefixed(tx(i))(i))(4)(""), times(captured)(4)(""), times(given (i) -> matched([tx(i), tx(i + 1)])(i))(4)(""), times(given (i) -> folded(i)(i))(4)(""), line("a")]
|> Ashes.Text.join(" ")
|> Ashes.IO.print
