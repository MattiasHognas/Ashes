// expect: t900,t901,t902|t900,t901,t902|t900,t901,t902|t900,t901,t902|t900,t901,t902/t800,t801,t802|t900|t900,t901,t902:t7|t900,t901,t902:t7|!t900|t900,t901,t902;|1000 ~ t1,t2|t1,t2|t1,t2|t1,t2|t1,t2/t800,t801,t802|t0t0|t1,t2:t0|t1,t2:t0|t1,t2t0!|t1,t2;t900,t901,t902;|1000 ~ t1,t2|t1,t2|t2,t2,t3,t4|t1,t2|t1,t2/t800,t801,t802|t0t0|t1,t2:t0|t1,t2:t0|t1,t2t0!|t1,t2;t900,t901,t902;|1000 ~ t3,t4|t3,t4|t2,t2,t3,t4|t1,t2|t3,t4/t800,t801,t802|t2t2|t3,t4:t2|t3,t4:t2|t3,t4t2!|t3,t4;t900,t901,t902;|1000 ~ t999,t1000|t999,t1000|t998,t998,t999,t1000|t997,t998|t999,t1000/t800,t801,t802|t998t998|t999,t1000:t998|t999,t1000:t998|t999,t1000t998!|t999,t1000;t749,t750;t499,t500;t249,t250;t900,t901,t902;|1000 ~ t1001,t1002|t1001,t1002|t1001,t1001,t1002,t1003|t997,t998|t1001,t1002/t800,t801,t802|t1000t1000|t1001,t1002:t1000|t1001,t1002:t1000|t1001,t1002t1000!|t1001,t1002;t999,t1000;t749,t750;t499,t500;t249,t250;t900,t901,t902;|1000
// A loop whose tail call hands on either a let bound over a match inside a match arm that owns
// what it matched, or the state it already had. The let's arena copy was made inside the arm's
// window and reclaimed with it, so the kept state read the next round's copy. Branches swapped,
// both branches lets, a match for the if, a second state, the state a text, a pair, a constructor
// or a closure, an accumulator of old states. 0, 1, 2, 3, 1,000 and 1,001 rounds, each read after
// 1,000 further allocations.
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1), tx(i + 2)]

type Box =
    | Box(List(Str), Str)
    | Hollow

type Kept =
    | Kept(List(Str), Str)
    | Gone

let bx i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(ls(i))

let join = Ashes.Text.join(",")

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(tx(n) :: acc)

let recursive swapped i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, _) ->
                    match x with
                        | _ :: t -> t
                        | [] -> []
                | Hollow -> st
        in
            swapped(i + 1)(n)(if i % 2 == 1
            then st
            else a)

let recursive bothLets i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, _) ->
                    match x with
                        | _ :: t -> t
                        | [] -> []
                | Hollow -> st
        in
            let b =
                match bx(i + 1) with
                    | Box(x, s) -> s :: x
                    | Hollow -> st
            in
                bothLets(i + 1)(n)(if i % 3 == 0
                then a
                else
                    if i % 3 == 1
                    then b
                    else st)

let recursive matched i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, _) ->
                    match x with
                        | _ :: t -> t
                        | [] -> []
                | Hollow -> st
        in
            matched(i + 1)(n)(match i % 3 with
                | 0 -> a
                | _ -> st)

let recursive twoStates i n st other =
    if i == n
    then join(st) + "/" + join(other)
    else
        let a =
            match bx(i) with
                | Box(x, _) ->
                    match x with
                        | _ :: t -> t
                        | [] -> []
                | Hollow -> other
        in
            twoStates(i + 1)(n)(if i % 2 == 0
            then a
            else st)(other)

let recursive text i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, s) ->
                    match x with
                        | h :: _ -> h + s
                        | [] -> s
                | Hollow -> st
        in
            text(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive pair i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, s) ->
                    match x with
                        | _ :: t -> (t, s)
                        | [] -> ([], s)
                | Hollow -> st
        in
            pair(i + 1)(n)(if i % 2 == 0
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
                        | _ :: t -> Kept(t)(s)
                        | [] -> Gone
                | Hollow -> st
        in
            constructor(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive closure i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, s) ->
                    match x with
                        | _ :: t ->
                            given (u) -> join(t) + s + u
                        | [] ->
                            given (u) -> u
                | Hollow -> st
        in
            closure(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive accumulating i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            match bx(i) with
                | Box(x, _) ->
                    match x with
                        | _ :: t -> t
                        | [] -> []
                | Hollow -> st
        in
            accumulating(i + 1)(n)(if i % 2 == 0
            then a
            else st)(if i % 250 == 0
            then st :: acc
            else acc)

let recursive showAll xs s =
    match xs with
        | [] -> s
        | x :: rest -> showAll(rest)(s + join(x) + ";")

let showKept k =
    match k with
        | Kept(t, s) -> join(t) + ":" + s
        | Gone -> "gone"

let pad u =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length
    |> Ashes.Text.fromInt

let recursive plain i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, _) ->
                    match x with
                        | _ :: t -> t
                        | [] -> []
                | Hollow -> st
        in
            plain(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let run n =
    (let l0 =
        900
        |> ls
        |> plain(0)(n)
    in
        let l1 =
            900
            |> ls
            |> swapped(0)(n)
        in
            let l2 =
                900
                |> ls
                |> bothLets(0)(n)
            in
                let l3 =
                    900
                    |> ls
                    |> matched(0)(n)
                in
                    let l4 =
                        800
                        |> ls
                        |> twoStates(0)(n)(ls(900))
                    in
                        let l5 =
                            900
                            |> tx
                            |> text(0)(n)
                        in
                            let l6 = pair(0)(n)((ls(900), tx(7)))
                            in
                                let l8 =
                                    7
                                    |> tx
                                    |> Kept(ls(900))
                                    |> constructor(0)(n)
                                in
                                    let l9 =
                                        closure(0)(n)(given (u) -> u + tx(900))
                                    in
                                        let l10 =
                                            accumulating(0)(n)(ls(900))([])
                                        in
                                            let p = pad(0)
                                            in
                                                join(l0) + "|" + join(l1) + "|" + join(l2) + "|" + join(l3) + "|" + l4 + "|" + l5 + "|" + (match l6 with
                                                    | (t, s) -> join(t) + ":" + s) + "|" + showKept(l8) + "|" + l9("!") + "|" + showAll(l10)("") + "|" + p)

Ashes.IO.print(run(0) + " ~ " + run(1) + " ~ " + run(2) + " ~ " + run(3) + " ~ " + run(1000) + " ~ " + run(1001))
