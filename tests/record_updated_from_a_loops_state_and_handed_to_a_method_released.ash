// expect: u/3/t1,t2 u/1/t2,t3 u/5/t1 6430
type Rec =
    | name: Str
    | jobs: List(Str)
    | num: Int

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = Rec(name = tx(i), jobs = [tx(i), tx(i + 1)], num = i)

let pr i = (tx(i), mk(i))

let nameOf (r: Rec) = r.name

trait Adv(a) =
    | adv : a -> a -> a

implement Adv(Rec) =
    | adv =
        given (x) ->
            given (o) -> x with name = "u"

let update (x: Rec) (o: Rec) = x with name = "u"

let recursive method i n (st: Rec) =
    if i == n
    then st
    else
        st
        |> Adv.adv((st with num = i))
        |> method(i + 1)(n)

let recursive matched i n (st: Rec) =
    if i == n
    then st
    else
        st
        |> Adv.adv((match pr(i) with
            | (_, x) -> st with jobs = x.jobs))
        |> matched(i + 1)(n)

let recursive called i n (st: Rec) =
    if i == n
    then st
    else
        st
        |> update((st with jobs = [tx(i)]))
        |> called(i + 1)(n)

let show (r: Rec) = r.name + "/" + Ashes.Text.fromInt(r.num) + "/" + Ashes.Text.join(",")(r.jobs)

let recursive rounds i acc =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(show(900
        |> mk
        |> method(0)(i % 7)) + show(90
        |> mk
        |> matched(0)(i % 5)) + show(9
        |> mk
        |> called(0)(i % 3))))

Ashes.IO.print(show(1
|> mk
|> method(0)(4)) + " " + show(1
|> mk
|> matched(0)(3)) + " " + show(5
|> mk
|> called(0)(2)) + " " + Ashes.Text.fromInt(rounds(200)(0)))
