// A cell written in what a match takes apart, or in a completed task that is awaited or forked, holds a
// reference to the loop's parameter: what the match binds is handed on, answered, kept in a list,
// captured by a closure, or read behind an await.
// expect: three4three4three430|three4321noise1,noise2,noise3,|13578|21|three4xx,three4x,three4,last4xxxcl4cc!600noise1,noise2,noise3,|
import Ashes.IO
import Ashes.Task
import Ashes.Text
let recursive size xs =
    match xs with
        | [] -> 0
        | x :: rest -> Ashes.Text.byteLength(x) + size(rest)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let recursive fill n acc =
    if n == 0
    then acc
    else fill(n - 1)("noise" + Ashes.Text.fromInt(n) :: acc)

let show t =
    Ashes.IO.write(match Ashes.Task.run(t) with
        | Ok(m) -> m + "|"
        | Error(m) -> "Error " + m)

let first =
    (let recursive handedOn i name acc =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> acc
            | Ok(_) ->
                if i == 0
                then acc
                else
                    match Some(name) with
                        | Some(m) -> handedOn(i - 1)(m)(acc + m)
                        | None -> acc
    in
        let n = handedOn(3)("three" + Ashes.Text.fromInt(4))("")
        in
            n + Ashes.Text.fromInt([]
            |> fill(5)
            |> size))
    |> async
    |> show

let second =
    (let recursive answered i name =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> "e"
            | Ok(_) ->
                match (Error(name), i) with
                    | (Error(m), 0) -> m
                    | (Error(m), k) -> answered(i - 1)(m + Ashes.Text.fromInt(k))
                    | (Ok(j), k) -> j
    in
        let n = answered(3)("three" + Ashes.Text.fromInt(4))
        in
            let z = fill(3)([])
            in n + joined(z))
    |> async
    |> show

let third =
    (let recursive awaited i names sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then sum
                else
                    let r = await Ashes.Task.fromResult(Error(names))
                    in
                        let _w = await Ashes.Task.sleep(0)
                        in
                            match r with
                                | Error(ys) -> awaited(i - 1)("n" + Ashes.Text.fromInt(i) :: names)(sum * 10 + size(ys))
                                | Ok(k) -> k
    in
        let n =
            awaited(4)(fill(2)([]))(0)
        in Ashes.Text.fromInt(n))
    |> async
    |> show

let fourth =
    (let recursive forked i name sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> Ok(sum)
            | Ok(_) ->
                if i == 0
                then Ok(sum)
                else
                    match await Ashes.Task.fork(Ashes.Task.fromResult(Error(name))) with
                        | Error(_) -> Ok(sum)
                        | Ok(h) ->
                            match await Ashes.Task.join(h) with
                                | Error(m) -> forked(i - 1)(name + "x")(sum + Ashes.Text.byteLength(m))
                                | Ok(k) -> Ok(k)
    in
        match forked(3)("three" + Ashes.Text.fromInt(4))(0) with
            | Ok(n) -> Ashes.Text.fromInt(n)
            | Error(m) -> m)
    |> async
    |> show

let recursive kept i name acc =
    if i == 0
    then acc
    else
        match (Some(name), i) with
            | (Some(m), k) ->
                let z = m
                in kept(i - 1)(name + "x")(z :: acc)
            | (None, k) -> acc

let recursive last i name =
    match (Some(name), i) with
        | (Some(m), 0) -> m
        | (Some(m), k) -> last(i - 1)(m + "x")
        | (None, k) -> name

let recursive captured i name =
    match Some(name) with
        | Some(m) ->
            if i == 0
            then
                given (x) -> m + x
            else captured(i - 1)(m + "c")
        | None ->
            given (x) -> x

let recursive same i name sum =
    match Some(name) with
        | Some(m) ->
            if i == 0
            then sum
            else same(i - 1)(name)(sum + Ashes.Text.byteLength(m))
        | None -> 0

let a = kept(3)("three" + Ashes.Text.fromInt(4))([])

let b = last(3)("last" + Ashes.Text.fromInt(4))

let c = captured(2)("cl" + Ashes.Text.fromInt(4))

let d = same(200)("cl" + Ashes.Text.fromInt(4))(0)

let z = fill(3)([])

Ashes.IO.write(joined(a) + b + c("!") + Ashes.Text.fromInt(d) + joined(z) + "|")
