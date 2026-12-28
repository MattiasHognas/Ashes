// expect: 1120
// A handle sits in a function whose parameter the arms' posts call on the operation's argument
// after the resumed work (`r + f(a)`), and so do a closure made beside the handle and a function
// held in a record. Such a post cannot own its captures, so it is an arena closure reading the
// argument at the handle's fold, after the performing function's `let` has released the counted
// list it bound, or with nothing owning a list passed straight from a call. The arm takes a
// reference for the post, the post gives it back after its body, and the perform site releases a
// call's result. Over 20 handled rounds of twenty-four performs.
type Ops =
    | len: List(Int) -> Int

capability Op =
    | viaParameter : List(Int) -> Unit
    | viaLocal : List(Int) -> Unit
    | viaRecord : List(Int) -> Unit

let recursive mk i =
    if i < 0
    then mk(-i)
    else [i, i + 1]

let bound i =
    (let m = mk(i)
    in
        let a = Op.viaParameter(m)
        in
            let b = Op.viaLocal(m)
            in
                let c = Op.viaRecord(m)
                in 1)

let fresh i =
    (let a =
        i
        |> mk
        |> Op.viaParameter
    in
        let b =
            i
            |> mk
            |> Op.viaLocal
        in
            let c =
                i
                |> mk
                |> Op.viaRecord
            in 1)

let recursive loop i n acc =
    if i == n
    then acc
    else loop(i + 1)(n)(acc + bound(i) + fresh(i + 1))

let run (f: List(Int) -> Int) (ops: Ops) (k: Int) =
    (let local =
        given (xs) -> Ashes.Collection.List.length(xs) + k - k
    in
        handle loop(0)(4)(0) with
            | Op.viaParameter(a) ->
                match resume(Unit) with
                    | r -> r + f(a)
            | Op.viaLocal(a) ->
                match resume(Unit) with
                    | r -> r + local(a)
            | Op.viaRecord(a) ->
                match resume(Unit) with
                    | r -> r + ops.len(a)
            | return(r) -> r)

let recursive rounds i acc =
    if i == 20
    then acc
    else
        rounds(i + 1)(acc + run(given (xs) -> Ashes.Collection.List.length(xs) + i - i)(Ops(len = given (xs) -> Ashes.Collection.List.length(xs) + i - i))(i))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
