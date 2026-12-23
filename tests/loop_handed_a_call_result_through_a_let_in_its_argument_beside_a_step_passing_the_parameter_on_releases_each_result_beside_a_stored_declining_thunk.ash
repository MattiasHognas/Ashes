// expect: used! / t900;t901|t901;t902:t903|t902:t903;z|z;t904|t904;t905t905,t906|t906,t907|t907,t908|t908,t9090|t909;t910:t9110 / t0|t0;t1||t0|t0t905,t906|t0|t0|t00|t00 / t0|z||t0|t0t1|t0|t0|t00|t00 / t2;t3|t2:t3;z||t2;t3|t2;t3t1|t2|t2|t22|t2;t30 / 61
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

// A loop hands its arena parameter a call's result on one back edge, through a let in the argument
// (`loop(i + 1)(n)(let x = mk(i) in part(x))`), and passes the parameter on unchanged on the other.
// The result read behind the let's slot was taken for no call result, and where it was parked, the
// back edge that copies over an amortized reset had no release for the round's reference: one
// value for each such round.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Zero

let tx i = "t" + Ashes.Text.fromInt(i)

let mkr i =
    match i % 4 with
        | 0 ->
            i
            |> tx
            |> Name
        | 1 -> Jobs([tx(i)])
        | 2 ->
            Two(tx(i))([tx(i + 1)])
        | _ -> Zero

let mk i = [mkr(i), mkr(i + 1)]

let sr r =
    match r with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

type Rec =
    | items: List(Str)
    | count: Int

let part (x: List(R)) =
    match x with
        | Two(s, js) :: _ -> [Name(s), Jobs(js)]
        | h :: _ -> [h]
        | [] -> []

let same (x: List(R)) = x

let rest (x: List(R)) =
    match x with
        | _ :: t -> t
        | [] -> []

let mks i = [tx(i), tx(i + 1)]

let parts (x: List(Str)) =
    match x with
        | h :: _ -> [h]
        | [] -> []

let recursive inLast i n st =
    if i == n
    then st
    else
        if i % 2 == 0
        then loop2(i)(n)(st)
        else inLast(i + 1)(n)(st)
and loop2 i n st =
    inLast(i + 1)(n)(let x = mk(i)
    in part(x))

let recursive viaLet i n st =
    if i == n
    then st
    else
        if i % 2 == 0
        then
            viaLet(i + 1)(n)(let x = mk(i)
            in part(x))
        else viaLet(i + 1)(n)(st)

let recursive bothBranches i n st =
    if i == n
    then st
    else
        if i % 2 == 0
        then
            bothBranches(i + 1)(n)(let x = mk(i)
            in same(x))
        else
            bothBranches(i + 1)(n)(let y = mk(i + 1)
            in rest(y))

let recursive twoLets i n st =
    if i == n
    then st
    else
        if i % 3 == 0
        then
            twoLets(i + 1)(n)(let x = mk(i)
            in
                let y = part(x)
                in rest(y))
        else twoLets(i + 1)(n)(st)

let recursive matchInArgument i n st =
    if i == n
    then st
    else
        if i % 2 == 0
        then
            matchInArgument(i + 1)(n)(match mk(i) with
                | h :: _ ->
                    let x = [h, h]
                    in part(x)
                | [] -> st)
        else
            matchInArgument(i + 1)(n)(if i % 3 == 0
            then
                let x = mk(i)
                in part(x)
            else st)

let recursive firstOfTwo i n st (other: List(Str)) =
    if i == n
    then (st, other)
    else
        if i % 2 == 0
        then
            firstOfTwo(i + 1)(n)(let x = mk(i)
            in part(x))(other)
        else
            firstOfTwo(i + 1)(n)(st)(let y = mks(i)
            in parts(y))

let recursive strings i n st =
    if i == n
    then st
    else
        if i % 2 == 0
        then
            strings(i + 1)(n)(let x = mks(i)
            in parts(x))
        else strings(i + 1)(n)(st)

let recursive options i n st =
    if i == n
    then st
    else
        if i % 2 == 0
        then
            options(i + 1)(n)(let x = mks(i)
            in
                x
                |> parts
                |> Some)
        else options(i + 1)(n)(st)

let recursive records i n st =
    if i == n
    then st
    else
        if i % 2 == 0
        then
            records(i + 1)(n)(let x = mks(i)
            in Rec(items = parts(x), count = i))
        else records(i + 1)(n)(st)

let recursive spare (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        spare(i - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(i)))

let show (rs: List(R)) =
    rs
    |> Ashes.Collection.List.map(sr)
    |> Ashes.Text.join(";")

let one (n: Int) =
    (let a =
        900
        |> mk
        |> viaLet(0)(n)
    in
        let b =
            901
            |> mk
            |> bothBranches(0)(n)
        in
            let c =
                902
                |> mk
                |> twoLets(0)(n)
            in
                let d =
                    903
                    |> mk
                    |> matchInArgument(0)(n)
                in
                    let e =
                        905
                        |> mks
                        |> firstOfTwo(0)(n)(mk(904))
                    in
                        let f =
                            906
                            |> mks
                            |> strings(0)(n)
                        in
                            let g =
                                907
                                |> mks
                                |> Some
                                |> options(0)(n)
                            in
                                let h = records(0)(n)(Rec(items = mks(908), count = 0))
                                in
                                    let k =
                                        909
                                        |> mk
                                        |> inLast(0)(n)
                                    in
                                        let later = spare(1000)(0)
                                        in
                                            show(a) + "|" + show(b) + "|" + show(c) + "|" + show(d) + "|" + (match e with
                                                | (r, s) -> show(r) + Ashes.Text.join(",")(s)) + "|" + Ashes.Text.join(",")(f) + "|" + (match g with
                                                | Some(s) -> Ashes.Text.join(",")(s)
                                                | None -> "none") + "|" + (match h with
                                                | Rec(s, m) -> Ashes.Text.join(",")(s) + Ashes.Text.fromInt(m)) + "|" + show(k) + Ashes.Text.fromInt(later - later))

Ashes.IO.print(usedThunk(Unit) + " / " + one(0) + " / " + one(1) + " / " + one(2) + " / " + one(3) + " / " + Ashes.Text.fromInt(1000
|> one
|> Ashes.Text.byteLength))
