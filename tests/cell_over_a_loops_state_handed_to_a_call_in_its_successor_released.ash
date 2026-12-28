// expect: t3 lt2 st3t5t4t3t2t1 2600
type W =
    | One(Str)
    | Two(Str, Str)

type Run =
    | name: Str
    | go: Unit -> Str

let tx (i: Int) = "t" + Ashes.Text.fromInt(i % 10)

let cut (s: Str) =
    if Ashes.Text.length(s) > 60
    then ""
    else s

let read (v: W) (d: Str) =
    match v with
        | One(s) -> s + d
        | Two(s, t) -> t + d

let first vs =
    match vs with
        | One(s) :: _ -> s
        | Two(s, _) :: _ -> s
        | [] -> ""

let recursive said xs acc =
    match xs with
        | [] -> acc
        | Ok(g) :: rest -> said(rest)(acc + g)
        | Error(e) :: rest -> said(rest)(acc + e)

trait Adv(a) =
    | adv : a -> a -> a

implement Adv(Run) =
    | adv =
        given (x) ->
            given (o) -> Run(name = x.name, go = x.go)

let recursive called (i: Int) (st: Str) =
    if i <= 0
    then st
    else
        ""
        |> read(if i % 3 == 0
        then
            i
            |> tx
            |> Two(st)
        else One(st))
        |> cut
        |> called(i - 1)

let recursive listed (i: Int) (st: Str) =
    if i <= 0
    then st
    else
        One(st) :: Two(tx(i))(st) :: []
        |> first
        |> cut
        |> listed(i - 1)

let recursive constrained (i: Int) (st: Str) =
    if i <= 0
    then st
    else
        ""
        |> said(Error(st) :: Ok(tx(i)) :: [])
        |> cut
        |> constrained(i - 1)

let recursive method (i: Int) (st: Run) =
    if i <= 0
    then st
    else
        st
        |> Adv.adv(Run(name = tx(i), go = st.go))
        |> method(i - 1)

let recursive total (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let made = tx(i)
        in
            let run =
                method(i % 4)(Run(name = tx(i), go = given (u: Unit) -> made))
            in
                total(i - 1)(acc + Ashes.Text.length(called(i % 5)(tx(i)) + listed(2)(tx(i)) + constrained(i % 4)(tx(i)) + run.name + run.go(Unit)))

Ashes.IO.print(called(4)("c" + tx(1)) + " " + listed(3)("l" + tx(2)) + " " + constrained(5)("s" + tx(3)) + " " + Ashes.Text.fromInt(total(200)(0)))
