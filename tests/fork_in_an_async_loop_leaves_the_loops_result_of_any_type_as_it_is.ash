// A child an async loop forks is registered with the async body around the loop. The loop had a task
// group of its own, whose end read the loop's bare result as a Result: a loop answering an Int, a Float
// or a Bool that forked anywhere ended the program, and one answering a cell could hand out the child's
// error in its place. A child still waiting when the body ends is cancelled, so the one forked in the
// last round never fails.
// expect: Ok 40|Error failed int3|Ok 40|Error failed int1|Ok 40|Ok 40|Ok 2.5|Error failed float3|Ok 2.5|Error failed float1|Ok 2.5|Ok 2.5|Ok true|Error failed bool3|Ok true|Error failed bool1|Ok true|Ok true|Ok unit|Error failed unit3|Ok unit|Error failed unit1|Ok unit|Ok unit|Ok s0|Error failed str3|Ok s0|Error failed str1|Ok s0|Ok s0|Ok a0,b|Error failed list3|Ok a0,b|Error failed list1|Ok a0,b|Ok a0,b|Ok n05|Error failed record3|Ok n05|Error failed record1|Ok n05|Ok n05|end
import Ashes.IO
import Ashes.Task
import Ashes.Text
let say text = Ashes.IO.write(text + "|")

type Point =
    | x: Int
    | name: Str

let child ok m =
    async(match await Ashes.Task.sleep(0) with
        | Error(_) -> m
        | Ok(_) ->
            let _c =
                if ok
                then Error("none")
                else
                    await Ashes.Task.fork(Ashes.Task.fromResult(Error("failed " + m)))
            in m + "!")

let show text t =
    say(match Ashes.Task.run(t) with
        | Ok(v) -> "Ok " + text(v)
        | Error(m) -> "Error " + m)

let intTask round ok =
    async(let recursive loop i =
        match await Ashes.Task.sleep(1) with
            | Error(_) -> i + 40
            | Ok(_) ->
                let _c =
                    if i == round
                    then
                        await Ashes.Task.fork(child(ok)("int" + Ashes.Text.fromInt(i)))
                    else Error("none")
                in
                    if i == 0
                    then i + 40
                    else loop(i - 1)
    in loop(3))

let _int1 =
    true
    |> intTask(3)
    |> show(given (n) -> Ashes.Text.fromInt(n))

let _int2 =
    false
    |> intTask(3)
    |> show(given (n) -> Ashes.Text.fromInt(n))

let _int3 =
    true
    |> intTask(1)
    |> show(given (n) -> Ashes.Text.fromInt(n))

let _int4 =
    false
    |> intTask(1)
    |> show(given (n) -> Ashes.Text.fromInt(n))

let _int5 =
    true
    |> intTask(0)
    |> show(given (n) -> Ashes.Text.fromInt(n))

let _int6 =
    false
    |> intTask(0)
    |> show(given (n) -> Ashes.Text.fromInt(n))

let floatTask round ok =
    async(let recursive loop i =
        match await Ashes.Task.sleep(1) with
            | Error(_) -> 2.5
            | Ok(_) ->
                let _c =
                    if i == round
                    then
                        await Ashes.Task.fork(child(ok)("float" + Ashes.Text.fromInt(i)))
                    else Error("none")
                in
                    if i == 0
                    then 2.5
                    else loop(i - 1)
    in loop(3))

let _float1 =
    true
    |> floatTask(3)
    |> show(given (n) -> Ashes.Text.fromFloat(n))

let _float2 =
    false
    |> floatTask(3)
    |> show(given (n) -> Ashes.Text.fromFloat(n))

let _float3 =
    true
    |> floatTask(1)
    |> show(given (n) -> Ashes.Text.fromFloat(n))

let _float4 =
    false
    |> floatTask(1)
    |> show(given (n) -> Ashes.Text.fromFloat(n))

let _float5 =
    true
    |> floatTask(0)
    |> show(given (n) -> Ashes.Text.fromFloat(n))

let _float6 =
    false
    |> floatTask(0)
    |> show(given (n) -> Ashes.Text.fromFloat(n))

let boolTask round ok =
    async(let recursive loop i =
        match await Ashes.Task.sleep(1) with
            | Error(_) -> true
            | Ok(_) ->
                let _c =
                    if i == round
                    then
                        await Ashes.Task.fork(child(ok)("bool" + Ashes.Text.fromInt(i)))
                    else Error("none")
                in
                    if i == 0
                    then true
                    else loop(i - 1)
    in loop(3))

let _bool1 =
    true
    |> boolTask(3)
    |> show(given (b) ->
        if b
        then "true"
        else "false")

let _bool2 =
    false
    |> boolTask(3)
    |> show(given (b) ->
        if b
        then "true"
        else "false")

let _bool3 =
    true
    |> boolTask(1)
    |> show(given (b) ->
        if b
        then "true"
        else "false")

let _bool4 =
    false
    |> boolTask(1)
    |> show(given (b) ->
        if b
        then "true"
        else "false")

let _bool5 =
    true
    |> boolTask(0)
    |> show(given (b) ->
        if b
        then "true"
        else "false")

let _bool6 =
    false
    |> boolTask(0)
    |> show(given (b) ->
        if b
        then "true"
        else "false")

let unitTask round ok =
    async(let recursive loop i =
        match await Ashes.Task.sleep(1) with
            | Error(_) -> Unit
            | Ok(_) ->
                let _c =
                    if i == round
                    then
                        await Ashes.Task.fork(child(ok)("unit" + Ashes.Text.fromInt(i)))
                    else Error("none")
                in
                    if i == 0
                    then Unit
                    else loop(i - 1)
    in loop(3))

let _unit1 =
    true
    |> unitTask(3)
    |> show(given (_) -> "unit")

let _unit2 =
    false
    |> unitTask(3)
    |> show(given (_) -> "unit")

let _unit3 =
    true
    |> unitTask(1)
    |> show(given (_) -> "unit")

let _unit4 =
    false
    |> unitTask(1)
    |> show(given (_) -> "unit")

let _unit5 =
    true
    |> unitTask(0)
    |> show(given (_) -> "unit")

let _unit6 =
    false
    |> unitTask(0)
    |> show(given (_) -> "unit")

let strTask round ok =
    async(let recursive loop i =
        match await Ashes.Task.sleep(1) with
            | Error(_) -> "s" + Ashes.Text.fromInt(i)
            | Ok(_) ->
                let _c =
                    if i == round
                    then
                        await Ashes.Task.fork(child(ok)("str" + Ashes.Text.fromInt(i)))
                    else Error("none")
                in
                    if i == 0
                    then "s" + Ashes.Text.fromInt(i)
                    else loop(i - 1)
    in loop(3))

let _str1 =
    true
    |> strTask(3)
    |> show(given (s) -> s)

let _str2 =
    false
    |> strTask(3)
    |> show(given (s) -> s)

let _str3 =
    true
    |> strTask(1)
    |> show(given (s) -> s)

let _str4 =
    false
    |> strTask(1)
    |> show(given (s) -> s)

let _str5 =
    true
    |> strTask(0)
    |> show(given (s) -> s)

let _str6 =
    false
    |> strTask(0)
    |> show(given (s) -> s)

let listTask round ok =
    async(let recursive loop i =
        match await Ashes.Task.sleep(1) with
            | Error(_) -> ["a" + Ashes.Text.fromInt(i), "b"]
            | Ok(_) ->
                let _c =
                    if i == round
                    then
                        await Ashes.Task.fork(child(ok)("list" + Ashes.Text.fromInt(i)))
                    else Error("none")
                in
                    if i == 0
                    then ["a" + Ashes.Text.fromInt(i), "b"]
                    else loop(i - 1)
    in loop(3))

let _list1 =
    true
    |> listTask(3)
    |> show(Ashes.Text.join(","))

let _list2 =
    false
    |> listTask(3)
    |> show(Ashes.Text.join(","))

let _list3 =
    true
    |> listTask(1)
    |> show(Ashes.Text.join(","))

let _list4 =
    false
    |> listTask(1)
    |> show(Ashes.Text.join(","))

let _list5 =
    true
    |> listTask(0)
    |> show(Ashes.Text.join(","))

let _list6 =
    false
    |> listTask(0)
    |> show(Ashes.Text.join(","))

let recordTask round ok =
    async(let recursive loop i =
        match await Ashes.Task.sleep(1) with
            | Error(_) -> Point(x = i + 5, name = "n" + Ashes.Text.fromInt(i))
            | Ok(_) ->
                let _c =
                    if i == round
                    then
                        await Ashes.Task.fork(child(ok)("record" + Ashes.Text.fromInt(i)))
                    else Error("none")
                in
                    if i == 0
                    then Point(x = i + 5, name = "n" + Ashes.Text.fromInt(i))
                    else loop(i - 1)
    in loop(3))

let _record1 =
    true
    |> recordTask(3)
    |> show(given (p) -> p.name + Ashes.Text.fromInt(p.x))

let _record2 =
    false
    |> recordTask(3)
    |> show(given (p) -> p.name + Ashes.Text.fromInt(p.x))

let _record3 =
    true
    |> recordTask(1)
    |> show(given (p) -> p.name + Ashes.Text.fromInt(p.x))

let _record4 =
    false
    |> recordTask(1)
    |> show(given (p) -> p.name + Ashes.Text.fromInt(p.x))

let _record5 =
    true
    |> recordTask(0)
    |> show(given (p) -> p.name + Ashes.Text.fromInt(p.x))

let _record6 =
    false
    |> recordTask(0)
    |> show(given (p) -> p.name + Ashes.Text.fromInt(p.x))

Ashes.IO.print("end")
