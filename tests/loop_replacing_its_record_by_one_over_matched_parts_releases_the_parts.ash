// expect: t999,t1000:t998 t999,t1000:t998 t999,t1000:t998/500 t1000:t999+t1000 t998,1000 t3,t4:t2
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1), tx(i + 2)]

type Box =
    | Box(List(Str), Str)
    | Hollow

type Rec =
    | names: List(Str)
    | label: Str

type Pair =
    | Pair(List(Str), Str)

let bx i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(ls(i))

let showRec r = Ashes.Text.join(",")(r.names) + ":" + r.label

let showPair p =
    match p with
        | Pair(a, b) -> Ashes.Text.join(",")(a) + ":" + b

let recursive record i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, s) ->
                    match x with
                        | _ :: t -> Rec(names = t, label = s)
                        | [] -> Rec(names = [], label = s)
                | Hollow -> st
        in
            record(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive constructor i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, s) ->
                    match x with
                        | _ :: t -> Pair(t)(s)
                        | [] -> Pair([])(s)
                | Hollow -> st
        in
            constructor(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive consed i n st acc =
    if i == n
    then
        showRec(st) + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(acc))
    else
        let a =
            match bx(i) with
                | Box(x, s) ->
                    match x with
                        | _ :: t -> Rec(names = t, label = s)
                        | [] -> Rec(names = [], label = s)
                | Hollow -> st
        in
            if i % 2 == 0
            then consed(i + 1)(n)(a)(a :: acc)
            else consed(i + 1)(n)(st)(acc)

let recursive derived i n st =
    if i == n
    then st
    else
        let a =
            match bx(i * 4) with
                | Box(x, s) ->
                    match x with
                        | h :: t :: _ -> Rec(names = [t], label = h + "+" + t)
                        | _ -> Rec(names = x, label = s)
                | Hollow -> st
        in
            derived(i + 1)(n)(if i == 999
            then Rec(names = [tx(1000)], label = tx(999) + "+" + tx(1000))
            else a)

let recursive counted i n st (sum: Int) =
    if i == n
    then st.label + "," + Ashes.Text.fromInt(sum)
    else
        let a =
            match bx(i) with
                | Box(x, s) -> Rec(names = x, label = s)
                | Hollow -> st
        in
            counted(i + 1)(n)(if i % 2 == 0
            then a
            else st)(sum + 1)

let start = Rec(names = ls(900), label = tx(7))

Ashes.IO.print(showRec(record(0)(1000)(start)) + " " + showPair(7
|> tx
|> Pair(ls(900))
|> constructor(0)(1000)) + " " + consed(0)(1000)(start)([]) + " " + showRec(derived(0)(1000)(start)) + " " + counted(0)(1000)(start)(0) + " " + showRec(record(0)(3)(start)))
