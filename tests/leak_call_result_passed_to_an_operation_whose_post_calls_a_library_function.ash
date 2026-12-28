// expect: 480
// A call's counted list is passed straight to a capability operation whose arm leaves a post
// calling a library function on it after the resumed work (`r + Ashes.Collection.List.length(a)`):
// the post owns a reference to the list and shares the library function's closure, so the perform
// site releases the call's result and the fold releases the post's. Over 20 handled rounds of
// eight performs.
capability Op =
    | op : List(Str) -> Unit

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive mk i =
    if i < 0
    then mk(-i)
    else [tx(i), tx(i + 1)]

let step i =
    (let u =
        i
        |> mk
        |> Op.op
    in 1)

let recursive loop i n acc =
    if i == n
    then acc
    else loop(i + 1)(n)(acc + step(i) + step(i + 1))

let recursive rounds i acc =
    if i == 20
    then acc
    else
        rounds(i + 1)(acc + (handle loop(0)(4)(0) with
            | Op.op(a) ->
                match resume(Unit) with
                    | r -> r + Ashes.Collection.List.length(a)
            | return(r) -> r))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
