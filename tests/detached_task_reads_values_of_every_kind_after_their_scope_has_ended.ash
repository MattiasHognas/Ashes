// A task handed to spawn outlives the scope it was made in. It read its text, list, record or closure
// where the scope had left them, after their memory was given back and written over: each is the
// task's own now, a counted value by a reference, one in the arena by a copy.
// expect: made7!|made7bytes|made7,made8,lit,|made94|made7made1,made7,|made25|made3,made7,|dot|made73|made7-3|made3|Ok 2005|end|
import Ashes.Byte
import Ashes.IO
import Ashes.Task
import Ashes.Text
type Point =
    | x: Int
    | name: Str

type Shape =
    | Dot
    | Named(Str, Int)
    | Many(List(Str))

let say text = Ashes.IO.write(text + "|")

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let recursive fill n acc =
    if n == 0
    then acc
    else fill(n - 1)("noise" + Ashes.Text.fromInt(n) :: acc)

let recursive size xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> size(rest)(acc + 1)

// every task waits before it reads, while the body allocates over what the scope gave back
let shape s =
    match s with
        | Dot -> "dot"
        | Named(name, n) -> name + Ashes.Text.fromInt(n)
        | Many(xs) -> joined(xs)

let ofText ms m =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) -> say(m + "!"))

let ofBytes ms b =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) ->
            b
            |> Ashes.Byte.length
            |> Ashes.Byte.subText(b)(0)
            |> say)

let ofList ms xs =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) ->
            xs
            |> joined
            |> say)

let ofPoint ms p =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) -> say(p.name + Ashes.Text.fromInt(p.x)))

let ofPair ms pair =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) ->
            match pair with
                | (a, xs) -> say(a + joined(xs)))

let ofShape ms s =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) ->
            s
            |> shape
            |> say)

let ofCall ms f =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) ->
            3
            |> f
            |> say)

let make k = "made" + Ashes.Text.fromInt(k)

let prefixed text n = text + Ashes.Text.fromInt(n)

let run t =
    say(match Ashes.Task.run(t) with
        | Ok(v) -> "Ok " + Ashes.Text.fromInt(v)
        | Error(m) -> "Error " + m)

let start n =
    (let name = make(n)
    in
        let _a =
            name
            |> ofText(5)
            |> Ashes.Task.spawn
        in
            let _b =
                name + "bytes"
                |> Ashes.Byte.fromText
                |> ofBytes(15)
                |> Ashes.Task.spawn
            in
                let _c =
                    [name, make(8), "lit"]
                    |> ofList(25)
                    |> Ashes.Task.spawn
                in
                    let _d =
                        Point(x = 4, name = make(9))
                        |> ofPoint(35)
                        |> Ashes.Task.spawn
                    in
                        let _e =
                            (name, [make(1), name])
                            |> ofPair(45)
                            |> Ashes.Task.spawn
                        in
                            let _f =
                                5
                                |> Named(make(2))
                                |> ofShape(55)
                                |> Ashes.Task.spawn
                            in
                                let _g =
                                    Many([make(3), name])
                                    |> ofShape(65)
                                    |> Ashes.Task.spawn
                                in
                                    let _h =
                                        Dot
                                        |> ofShape(75)
                                        |> Ashes.Task.spawn
                                    in
                                        let _i =
                                            name
                                            |> prefixed
                                            |> ofCall(85)
                                            |> Ashes.Task.spawn
                                        in
                                            let _j =
                                                (given (n) -> name + "-" + Ashes.Text.fromInt(n))
                                                |> ofCall(95)
                                                |> Ashes.Task.spawn
                                            in
                                                let _k =
                                                    make
                                                    |> ofCall(105)
                                                    |> Ashes.Task.spawn
                                                in Ashes.Text.byteLength(name))

let _r1 =
    (let r = start(7)
    in
        let noise =
            size(fill(2000)([]))(0)
        in
            match await Ashes.Task.sleep(200) with
                | Error(_) -> 0
                | Ok(_) -> r + noise)
    |> async
    |> run

let _end = say("end")
