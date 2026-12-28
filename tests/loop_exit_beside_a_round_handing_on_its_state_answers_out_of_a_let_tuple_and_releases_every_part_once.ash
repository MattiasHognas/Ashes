// expect: t8:t8 # t8!t8/t8 # O:t8,O:t7 # t7:t7,t7:q;t7 t5:t5 t1:t1,t1:q;t1 # t8:fresh7,t8:t8 # 8288
type Rec =
    | name: Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (tx(i), [tx(i)])

let recOf i = Rec(name = tx(i), jobs = [tx(i)])

let resOf i =
    if i % 2 == 0
    then Ok([tx(i)])
    else
        i
        |> tx
        |> Error

let showPair p =
    match p with
        | (s, js) -> s + ":" + Ashes.Text.join(";")(js)

let showPairs ps =
    ps
    |> Ashes.Collection.List.map(showPair)
    |> Ashes.Text.join(",")

let showRec (r: Rec) = r.name + "!" + Ashes.Text.join("/")(r.jobs)

let showRes r =
    match r with
        | Ok(js) -> "O:" + Ashes.Text.join(";")(js)
        | Error(e) -> "E:" + e

let recursive listed i n st =
    if i == n
    then
        let w =
            ([match st with
                | (s, js) -> (s, [s])], i)
        in
            match w with
                | (a, _) -> a
    else
        let r =
            if i % 3 == 0
            then st
            else mk(i)
        in listed(i + 1)(n)(r)

let recursive record i n (st: Rec) =
    if i == n
    then
        let w = (Rec(name = st.name, jobs = st.name :: st.jobs), i)
        in
            match w with
                | (a, _) -> a
    else
        let r =
            if i % 3 == 0
            then st
            else recOf(i)
        in record(i + 1)(n)(r)

let recursive result i n st =
    if i == n
    then
        let w =
            ((i, match st with
                | Ok(h :: _) -> Error(h)
                | Ok([]) -> Ok([])
                | Error(e) -> Ok([e])), st)
        in
            match w with
                | ((k, a), b) ->
                    if k % 2 == 1
                    then b
                    else a
    else
        let r =
            if i % 3 == 0
            then st
            else resOf(i)
        in result(i + 1)(n)(r)

let recursive both i n st last =
    if i == n
    then
        let w =
            ([st, match st with
                | (s, js) -> (s, "q" :: js)], last)
        in
            match w with
                | (a, b) ->
                    if i == 7
                    then b
                    else a
    else
        let r =
            if i % 3 == 0
            then st
            else mk(i)
        in
            both(i + 1)(n)(r)(if i % 2 == 0
            then [st]
            else last)

let recursive fresh i n st =
    if i == n
    then
        let w =
            ([if i % 2 == 0
            then st
            else
                match st with
                    | (s, _) -> (s, ["fresh" + Ashes.Text.fromInt(i - 2)]), st], i)
        in
            match w with
                | (a, _) -> a
    else
        let r =
            if i % 3 == 0
            then st
            else mk(i)
        in fresh(i + 1)(n)(r)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        let a =
            i
            |> mk
            |> listed(0)(9)
            |> Ashes.Collection.List.length
        in
            let b =
                Ashes.Text.byteLength(showRec(i
                |> recOf
                |> record(0)(6)) + showRes(i
                |> resOf
                |> result(0)(8)))
            in
                let c =
                    Ashes.Text.byteLength(showPairs(both(0)(i % 9)(mk(i))([])) + showPairs(i
                    |> mk
                    |> fresh(0)(9)))
                in rounds(i + 1)(acc + a + b + c)

let shownResults =
    showRes(1
    |> resOf
    |> result(0)(9)) + "," + showRes(1
    |> resOf
    |> result(0)(8))

let shownBoth =
    showPairs(both(0)(8)(mk(1))([])) + " " + showPairs(both(0)(7)(mk(1))([])) + " " + showPairs(both(0)(0)(mk(1))([]))

Ashes.IO.print(showPairs(1
|> mk
|> listed(0)(9)) + " # " + showRec(1
|> recOf
|> record(0)(9)) + " # " + shownResults + " # " + shownBoth + " # " + showPairs(1
|> mk
|> fresh(0)(9)) + " # " + Ashes.Text.fromInt(rounds(0)(0)))
