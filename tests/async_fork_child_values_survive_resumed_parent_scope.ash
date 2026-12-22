// A forked task and its parent share one arena. The parent resumes while the child is parked, leaves a
// scope it entered before its await, and allocates: the child's tuple must still be intact.
// expect: 280008
let recursive total =
    given (xs) ->
        given (acc) ->
            match xs with
                | [] -> acc
                | x :: rest -> total(rest)(acc + x)

let child =
    async(let _ = await Ashes.Task.sleep(2)
    in
        let pair = (Ashes.Text.fromInt(4) + "1", [1, 2, 3])
        in
            let _ = await Ashes.Task.sleep(60)
            in
                match pair with
                    | (s, a :: b :: c :: []) -> Ashes.Text.byteLength(s) + a + b + c
                    | _ -> -100)

let parent =
    async(match await Ashes.Task.fork(child) with
        | Error(_) -> -3
        | Ok(joiner) ->
            let n =
                let _ = await Ashes.Task.sleep(20)
                in 0
            in
                let s = total([7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7])(n)
                in
                    match await Ashes.Task.join(joiner) with
                        | Error(_) -> -2
                        | Ok(value) -> s * 1000 + value)

Ashes.IO.print(match Ashes.Task.run(parent) with
    | Ok(n) -> n
    | Error(_) -> -1)
